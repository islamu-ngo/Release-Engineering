using System.Text.RegularExpressions;
using Release.Core.Diagnostics;
using Release.Core.Models;

namespace Release.Core.Rules;

public static partial class CommitVocabulary
{
    private const string Identifier = "[a-z][a-z0-9-]*";

    [GeneratedRegex(@"\A" + Identifier + @"\z", RegexOptions.CultureInvariant, 100)]
    public static partial Regex IdentifierPattern();

    [GeneratedRegex(@"\A(?<type>" + Identifier + @")\((?<scope>" + Identifier + @")\)(?<bang>!)?:\s(?<subject>[^\r\n]+)\z",
        RegexOptions.CultureInvariant, 100)]
    public static partial Regex HeaderPattern();

    [GeneratedRegex(@"\A[A-Za-z][A-Za-z0-9-]*\z", RegexOptions.CultureInvariant, 100)]
    public static partial Regex TrailerPattern();

    public static string PublicGroup(string type) => type switch
    {
        "feat" => "Features",
        "fix" => "Bug Fixes",
        "perf" => "Performance",
        "revert" => "Reverts",
        "docs" => "Documentation",
        _ => "Changes",
    };
}
