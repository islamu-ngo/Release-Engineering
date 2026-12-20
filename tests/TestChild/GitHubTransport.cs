using System.Text.Json;
using System.Text.Json.Nodes;

// Each curl invocation is a new process. Only the wire responses and uploaded
// bytes survive between requests, never references to the local seal.
internal static class GitHubTransport
{
    private const string Upload = "POST releases/42/assets?name=";
    private static readonly string Scenario = Required("PUBLICATION_SCENARIO");

    private static string Required(string name) =>
        Environment.GetEnvironmentVariable(name) ?? throw new InvalidOperationException(name);

    private static string State(string name) => Path.Combine(Required("PUBLICATION_STATE"), name);

    private static JsonObject Release() => JsonNode.Parse(File.ReadAllText(State("release")))!.AsObject();

    private static JsonArray Assets() => File.Exists(State("assets"))
        ? JsonNode.Parse(File.ReadAllText(State("assets")))!.AsArray() : [];

    private static bool Downloaded => new FileInfo(State("downloads")) is { Exists: true, Length: > 0 };

    public static async Task<int> RunAsync(string[] args)
    {
        string Option(string flag, string fallback)
        {
            int index = Array.IndexOf(args, flag);
            return index >= 0 ? args[index + 1] : fallback;
        }

        string method = Option("-X", "GET");
        string route = args[^1].Split("/repos/example/project/", StringSplitOptions.None)[^1];
        string request = $"{method} {route}";
        if (method != "GET")
        {
            File.AppendAllText(State("writes"), request + "\n");
        }

        string tag = Required("TAG");
        string oid = Required("TAG_OBJECT");
        string commit = Required("COMMIT");
        switch (request)
        {
            case var _ when route == $"git/ref/tags/{tag}" && method == "GET":
                string sha = Scenario == "moved" && Downloaded ? commit : oid;
                return Reply(new { @ref = $"refs/tags/{tag}", @object = new { type = "tag", sha } });
            case var _ when route == $"git/tags/{oid}" && method == "GET":
                return Reply(new { sha = oid, tag, @object = new { type = "commit", sha = commit } });
            case var _ when request.StartsWith("GET releases?", StringComparison.Ordinal):
                return ListReleases(route);
            case "POST releases":
            case "PATCH releases/42":
                return WriteRelease(method, Option("--data-binary", ""));
            case "GET releases/42":
                return ReadRelease();
            case var _ when request.StartsWith(Upload, StringComparison.Ordinal):
                return await StoreAsync(Uri.UnescapeDataString(request[Upload.Length..]));
            case var _ when request.StartsWith("GET releases/42/assets?", StringComparison.Ordinal):
                return ListAssets();
            case var _ when request.StartsWith("GET releases/assets/", StringComparison.Ordinal):
                return await DownloadAsync(route.Split('/')[^1]);
            case var _ when request.StartsWith("GET commits/", StringComparison.Ordinal):
                return Author(route.Split('/')[^1]);
            default:
                await Console.Error.WriteLineAsync($"Unexpected request: {request}");
                return 99;
        }
    }

    private static int Reply(object body)
    {
        Console.WriteLine(JsonSerializer.Serialize(body));
        return 0;
    }

    private static int ListReleases(string route)
    {
        if (Scenario == "unavailable") return 22;
        if (Scenario == "collision" && route.EndsWith("&page=1", StringComparison.Ordinal))
        {
            return Reply(Enumerable.Repeat(new { tag_name = "unrelated" }, 100));
        }

        if (!File.Exists(State("release"))) return Reply(new JsonArray());
        JsonObject release = Release();
        if (Scenario == "collision") release["draft"] = false;
        return Reply(new[] { release });
    }

    private static int WriteRelease(string method, string data)
    {
        string json = data.StartsWith('@') ? File.ReadAllText(data[1..]) : data;
        JsonObject body = JsonNode.Parse(json)!.AsObject();
        JsonObject release;
        if (method == "POST")
        {
            release = body;
            release["id"] = 42;
        }
        else
        {
            File.WriteAllText(State("patch"), json);
            release = Release();
            foreach (var field in body) release[field.Key] = field.Value?.DeepClone();
        }

        File.WriteAllText(State("release"), release.ToJsonString());
        return Reply(release);
    }

    private static int ReadRelease()
    {
        JsonObject release = Release();
        switch (Scenario)
        {
            case "wrong-tag": release["tag_name"] = "v2.0.0"; break;
            case "wrong-flag": release["prerelease"] = false; break;
            case "private-body": release["body"] = new JsonObject { ["email"] = "secret@example.invalid" }; break;
            case "invalid-body": release["body"] = false; break;
            case "missing-body": release.Remove("body"); break;
            case "ambiguous-body": Console.WriteLine(release.ToJsonString()); break;
        }

        return Reply(release);
    }

    private static async Task<int> StoreAsync(string name)
    {
        if (name != Path.GetFileName(name) || name is "" or "." or "..") return 99;
        await using var input = Console.OpenStandardInput();
        await using var file = File.Create(State(name));
        await input.CopyToAsync(file);
        JsonArray assets = Assets();
        var asset = new JsonObject { ["id"] = assets.Count + 1, ["name"] = name, ["state"] = "uploaded", ["size"] = file.Length };
        assets.Add(asset);
        File.WriteAllText(State("assets"), assets.ToJsonString());
        if (Scenario == "ambiguous-upload") Console.WriteLine("""{"state":"failed"}""");
        return Reply(asset);
    }

    private static int ListAssets()
    {
        JsonArray assets = Assets();
        switch (Scenario)
        {
            case "missing": assets.RemoveAt(0); break;
            case "extra": assets.Add(new JsonObject { ["id"] = 99, ["name"] = "unexpected", ["state"] = "uploaded", ["size"] = 1 }); break;
            case "replaced" when Downloaded: assets[0]!["id"] = 999; break;
        }

        return Reply(assets);
    }

    private static async Task<int> DownloadAsync(string id)
    {
        string name = Assets().Single(asset => asset!["id"]!.ToString() == id)!["name"]!.GetValue<string>();
        File.AppendAllText(State("downloads"), name + "\n");
        await using var output = Console.OpenStandardOutput();
        byte[] bytes = Scenario == $"tamper-{name}" ? "corrupt"u8.ToArray() : File.ReadAllBytes(State(name));
        await output.WriteAsync(bytes);
        return 0;
    }

    private static int Author(string sha)
    {
        if (Scenario == "outage") return 22;
        if (Scenario == "ambiguous-author") Console.WriteLine("{}");
        string login = sha[0] switch
        {
            'a' or 'b' => "Sample-Dev",
            'c' => "private@example.invalid",
            'd' => "injected\n",
            _ => throw new InvalidDataException(sha),
        };
        return Reply(new { sha, author = new { type = "User", login }, commit = new { author = new { email = "secret@example.invalid" } } });
    }
}
