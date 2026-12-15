using System.Text.Json.Serialization;

namespace Release.Infrastructure.Json;

internal sealed record RenderingCommit(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("raw_message")] string RawMessage,
    [property: JsonPropertyName("footers")] IReadOnlyList<string> Footers,
    [property: JsonPropertyName("group")] string? Group,
    [property: JsonPropertyName("scope")] string? Scope,
    [property: JsonPropertyName("breaking")] bool Breaking,
    [property: JsonPropertyName("breaking_description")] string? BreakingDescription,
    [property: JsonPropertyName("conventional")] bool Conventional,
    [property: JsonPropertyName("merge_commit")] bool MergeCommit,
    [property: JsonPropertyName("extra")] RenderingCommitExtra Extra,
    [property: JsonPropertyName("links")] IReadOnlyList<string> Links,
    [property: JsonPropertyName("author")] RenderingSignature Author,
    [property: JsonPropertyName("committer")] RenderingSignature Committer,
    [property: JsonPropertyName("github")] RenderingCommitRemote GitHub,
    [property: JsonPropertyName("gitlab")] RenderingCommitRemote GitLab,
    [property: JsonPropertyName("gitea")] RenderingCommitRemote Gitea,
    [property: JsonPropertyName("bitbucket")] RenderingCommitRemote Bitbucket,
    [property: JsonPropertyName("azure_devops")] RenderingCommitRemote AzureDevOps);
