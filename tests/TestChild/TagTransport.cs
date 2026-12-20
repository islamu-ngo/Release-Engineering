using System.Text.Json;

internal static class TagTransport
{
    public static int Run(string[] args)
    {
        if (args is ["api", "repos/example/fixture/git/ref/tags/v0.1.0"]
            && Environment.GetEnvironmentVariable("REMOTE_TAG") is { } sha)
        {
            Console.WriteLine(JsonSerializer.Serialize(new { @object = new { type = "tag", sha } }));
            return 0;
        }

        if (args is ["api", "--paginate", "--slurp", "repos/example/fixture/releases?per_page=100"]
            && Environment.GetEnvironmentVariable("RELEASES") is { } pages)
        {
            // Deliberately preserve malformed pages and multiple top-level JSON documents.
            Console.WriteLine(pages);
            return 0;
        }

        return 64;
    }
}
