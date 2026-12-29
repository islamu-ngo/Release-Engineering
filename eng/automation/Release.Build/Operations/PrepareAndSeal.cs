using System.Text.Json;
using static Release.Build.Operations.VerifiedCli;

namespace Release.Build.Operations;

internal static class PrepareAndSeal
{
    private const string Packages = "release-packages.v1.json";
    private const string Images = "release-images.v1.json";

    public static async Task RunAsync(string root)
    {
        if (!OperatingSystem.IsLinux())
        {
            throw new InvalidDataException("Preparation requires a Linux runner.");
        }

        BuildProcess process = new(root, new Dictionary<string, string?>
        {
            ["LC_ALL"] = "C",
            ["SYFT_CHECK_FOR_APP_UPDATE"] = "false",
        });
        string version = Value("RELEASE_VERSION");
        string commit = Value("RELEASE_COMMIT");
        string stage = FullPath("STAGE");
        if (!Directory.Exists(stage) || !Unlinked(stage))
        {
            throw new InvalidDataException("A regular staging directory is required.");
        }

        foreach (string file in Directory.EnumerateFileSystemEntries(stage))
        {
            if (!Portable(Path.GetFileName(file)) || !await IsRegularFileAsync(process, file))
            {
                throw new InvalidDataException("Use flat regular package files with portable filenames.");
            }
        }

        string config = Value("NFPM_CONFIG");
        if (config.Length != 0)
        {
            config = Path.GetFullPath(config);
        }
        string[] formats = Value("NFPM_FORMATS") is { Length: > 0 } list ? list.Split(',') : [];
        if ((config.Length > 0 || formats.Length > 0) && (formats.Length == 0
            || formats.Any(item => item is not ("deb" or "rpm" or "apk" or "archlinux")) || !await IsRegularFileAsync(process, config)))
        {
            throw new InvalidDataException("Provide both nFPM config and supported packagers.");
        }

        string scans = Value("SBOM_FILES");
        string[] names = scans.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        foreach (string name in names)
        {
            if (!Portable(name))
            {
                throw new InvalidDataException("Invalid SBOM subject.");
            }

            if (formats.Length == 0 && !await IsRegularFileAsync(process, Path.Combine(stage, name)))
            {
                throw new InvalidDataException("Missing SBOM subject.");
            }
        }

        string temp = FullPath("RUNNER_TEMP");
        string output = FullPath("GITHUB_OUTPUT");
        if (!Directory.Exists(temp) || !Unlinked(temp) || Within(temp, root) || Within(temp, stage)
            || !Within(output, temp) || Within(output, stage) || !Unlinked(Path.GetDirectoryName(output)!)
            || (new FileInfo(output).LinkTarget is not null || Path.Exists(output) && !await IsRegularFileAsync(process, output)))
        {
            throw new InvalidDataException("Expected private runner storage and a regular runner output path.");
        }

        string scratch = Path.Combine(temp, "release." + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        bool retained = false;
        try
        {
            string bootstrap = Directory.CreateDirectory(Path.Combine(scratch, "bootstrap")).FullName;
            var cli = await VerifiedCli.ResolveAsync(process, bootstrap);
            if (version.Length == 0 || Value("GITHUB_REF") != "refs/tags/v" + version)
            {
                throw new InvalidDataException("Event tag differs from verified release version.");
            }

            if (Value("GITHUB_SHA") != commit || await HeadAsync(process) != commit)
            {
                throw new InvalidDataException("Checkout or event differs from verified release commit.");
            }

            List<string> tools = ["git-cliff", "oasdiff"];
            if (formats.Length > 0)
            {
                tools.Add("nfpm");
            }

            if (scans.Length > 0)
            {
                tools.Add("syft");
            }

            var receipt = CliResult.ReadTools(await cli.ToolsAsync(tools), tools);
            foreach (string format in formats)
            {
                await receipt[tools.IndexOf("nfpm")].RunAsync(process, "prepare-package",
                    ["package", "--config", config, "--packager", format, "--target", stage + Path.DirectorySeparatorChar]);
            }

            foreach (string name in names)
            {
                string subject = Path.Combine(stage, name);
                string sbom = subject + ".cdx.json";
                if (!await IsRegularFileAsync(process, subject))
                {
                    throw new InvalidDataException("Invalid or missing SBOM subject.");
                }

                if (Path.Exists(sbom) || new FileInfo(sbom).LinkTarget is not null)
                {
                    throw new InvalidDataException("SBOM already exists.");
                }

                await receipt[tools.IndexOf("syft")].RunAsync(process, "prepare-scan", ["scan", "file:" + subject, "-o", "cyclonedx-json=" + sbom]);
                if (!await IsRegularFileAsync(process, sbom))
                {
                    throw new InvalidDataException("Invalid CycloneDX output file.");
                }

                using var report = await ReadJsonAsync(sbom);
                if (report.RootElement.ValueKind != JsonValueKind.Object
                    || !report.RootElement.TryGetProperty("bomFormat", out var bom) || bom.ValueKind != JsonValueKind.String || !bom.ValueEquals("CycloneDX")
                    || !report.RootElement.TryGetProperty("specVersion", out var spec) || spec.ValueKind != JsonValueKind.String)
                {
                    throw new InvalidDataException("Invalid CycloneDX report.");
                }
            }

            string prepared = Path.Combine(scratch, "prepared");
            string seal = Path.Combine(scratch, "sealed");
            string catalog = Path.Combine(stage, Packages);
            string[] identity = ["--version", version, "--commit", commit];
            await cli.RunAsync("prepare-manifest", ["build-package-manifest", "--directory", stage, .. identity, "--output", catalog]);
            List<string> arguments = ["prepare", "--version", version, "--package-manifest", catalog, "--output-dir", prepared];
            if (Value("RELEASE_DIR") is { Length: > 0 } releaseDir)
            {
                arguments.AddRange(["--release-dir", releaseDir]);
            }

            if (File.Exists(Path.Combine(stage, Images)))
            {
                arguments.AddRange(["--image-manifest", Path.Combine(stage, Images)]);
            }

            await cli.RunAsync("prepare-release", [.. arguments]);
            if (await HeadAsync(process) != commit)
            {
                throw new InvalidDataException("Checkout changed during preparation.");
            }

            await cli.RunAsync("prepare-seal", ["seal-artifacts", "--directory", stage, "--prepared-dir", prepared,
                .. identity, "--tag", "v" + version, "--output-dir", seal]);
            await cli.RunAsync("prepare-verify", ["verify-checksums", "--directory", seal, .. identity, "--tag", "v" + version]);
            string subjects = await SubjectsAsync(seal);
            Directory.Delete(bootstrap, true);
            Directory.Delete(prepared, true);
            await File.AppendAllTextAsync(output, $"directory={seal}\nsubjects={subjects}\n");
            retained = true;
        }
        finally
        {
            if (!retained)
            {
                Directory.Delete(scratch, true);
            }
        }
    }

    private static async Task<string> SubjectsAsync(string seal)
    {
        using MemoryStream buffer = new();
        using (Utf8JsonWriter writer = new(buffer))
        {
            writer.WriteStartArray();
            writer.WriteStringValue("files");
            using var packages = await ReadJsonAsync(Path.Combine(seal, Packages));
            foreach (var package in packages.RootElement.GetProperty("packages").EnumerateArray())
            {
                if (package.TryGetProperty("sbomFileName", out var sbom) && sbom.ValueKind == JsonValueKind.String)
                {
                    writer.WriteStringValue(package.GetProperty("fileName").GetString());
                }
            }

            string catalog = Path.Combine(seal, Images);
            if (File.Exists(catalog))
            {
                using var images = await ReadJsonAsync(catalog);
                foreach (var image in images.RootElement.GetProperty("images").EnumerateArray())
                {
                    foreach (var reference in image.GetProperty("canonicalReferences").EnumerateArray())
                    {
                        writer.WriteStringValue(reference.GetString());
                    }
                }
            }

            writer.WriteEndArray();
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static async Task<JsonDocument> ReadJsonAsync(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length is <= 0 or > 16 * 1024 * 1024)
        {
            throw new InvalidDataException("Invalid preparation document size.");
        }

        byte[] content = new byte[(int)stream.Length];
        await stream.ReadExactlyAsync(content);
        if (stream.ReadByte() != -1)
        {
            throw new InvalidDataException("Preparation document grew during capture.");
        }

        return JsonDocument.Parse(content, new JsonDocumentOptions { AllowDuplicateProperties = false });
    }

    private static Task<string> HeadAsync(BuildProcess process) => process.RunAsync("prepare-head", "git", ["rev-parse", "HEAD"]);

    private static string FullPath(string key) => Value(key) is { Length: > 0 } value && !value.Any(char.IsControl)
        ? Path.TrimEndingDirectorySeparator(Path.GetFullPath(value)) : throw new InvalidDataException($"Invalid {key} path.");

    private static bool Within(string path, string directory)
    {
        string relative = Path.GetRelativePath(directory, path);
        return relative != ".." && !relative.StartsWith("../", StringComparison.Ordinal) && !Path.IsPathRooted(relative);
    }

    private static bool Portable(string name) => name.Length > 0 && char.IsAsciiLetterOrDigit(name[0])
        && name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '.' or '_' or '+' or '~' or '-');
}
