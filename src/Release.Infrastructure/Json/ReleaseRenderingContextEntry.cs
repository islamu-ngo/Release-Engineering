using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed record ReleaseRenderingContextEntry(
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("commits")] IReadOnlyList<RenderingCommit> Commits,
    [property: JsonPropertyName("extra")] RenderingExtraContext Extra,
    [property: JsonPropertyName("submodule_commits")] IReadOnlyDictionary<string, IReadOnlyList<RenderingCommit>> SubmoduleCommits,
    [property: JsonPropertyName("github")] RenderingReleaseRemote GitHub,
    [property: JsonPropertyName("gitlab")] RenderingReleaseRemote GitLab,
    [property: JsonPropertyName("gitea")] RenderingReleaseRemote Gitea,
    [property: JsonPropertyName("bitbucket")] RenderingReleaseRemote Bitbucket,
    [property: JsonPropertyName("azure_devops")] RenderingReleaseRemote AzureDevOps);
