namespace Release.Core.Diagnostics;

public static class DiagnosticCodes
{
    public const string ConfigEmpty = "config_empty";
    public const string ConfigNotFound = "config_not_found";
    public const string ConfigTooLarge = "config_too_large";
    public const string ConfigYamlInvalid = "config_yaml_invalid";
    public const string ConfigYamlAliasRejected = "config_yaml_alias_rejected";
    public const string ConfigDuplicateKey = "config_duplicate_key";
    public const string ConfigUnknownKey = "config_unknown_key";
    public const string ConfigMissingRequired = "config_missing_required";
    public const string ConfigInvalidType = "config_invalid_type";
    public const string ConfigSchemaUnsupported = "config_schema_unsupported";
    public const string ConfigNamespaceInvalid = "config_namespace_invalid";
    public const string ConfigPathInvalid = "config_path_invalid";
    public const string ConfigSlugInvalid = "config_slug_invalid";
    public const string ConfigUrlInvalid = "config_url_invalid";
    public const string ConfigIdentifierInvalid = "config_identifier_invalid";
    public const string ConfigDuplicateValue = "config_duplicate_value";
    public const string ConfigValueInvalid = "config_value_invalid";
    public const string ConfigDifferInvalid = "config_differ_invalid";

    public const string PathRootInvalid = "path_root_invalid";
    public const string PathInvalid = "path_invalid";
    public const string IoWriteFailed = "io_write_failed";
    public const string PathSymlinkRejected = "path_symlink_rejected";
    public const string PathEscapeRejected = "path_escape_rejected";
    public const string OutputExistsNoClobber = "output_exists_no_clobber";

    public const string PolicyInvalid = "policy_invalid";
    public const string ScopeOverlap = "policy_scope_overlap";
    public const string CommitMessageEmpty = "commit_message_empty";
    public const string CommitMessageTooLarge = "commit_message_too_large";
    public const string CommitFormatInvalid = "commit_format_invalid";
    public const string CommitTypeUnknown = "commit_type_unknown";
    public const string CommitScopeUnknown = "commit_scope_unknown";
    public const string CommitBreakingMismatch = "commit_breaking_mismatch";
    public const string CommitBreakingDescriptionEmpty = "commit_breaking_description_empty";
    public const string CommitBreakingCannotSkip = "commit_breaking_cannot_skip";
    public const string CommitSkipReasonMissing = "commit_skip_reason_missing";
    public const string CommitTrailerDuplicate = "commit_trailer_duplicate";
    public const string ChangeIdInvalid = "commit_change_id_invalid";

    public const string ReleaseEmbargoViolation = "release_embargo_violation";
    public const string ReleaseSecretDetected = "release_secret_detected";
    public const string ReleasePiiEmailDetected = "release_pii_email_detected";
    public const string ReleaseRequiredImpactMissing = "release_required_impact_missing";
    public const string ReleaseBaselineMissing = "release_baseline_missing";
    public const string ReleaseVersionMismatch = "release_version_mismatch";
    public const string ReleaseVersionNotMonotonic = "release_version_not_monotonic";
    public const string ReleaseSemVerBumpMismatch = "release_semver_bump_mismatch";
    public const string ReleaseDateInvalid = "release_date_invalid";

    public const string CliffConfigUnsafePreprocessor = "cliff_config_unsafe_preprocessor";
    public const string CliffConfigNotOffline = "cliff_config_not_offline";
    public const string CliffExecutionFailed = "cliff_execution_failed";
    public const string CliffOutputEmailLeaked = "cliff_output_email_leaked";

    public const string OasDiffSpecParseFailed = "oasdiff_spec_parse_failed";
    public const string OasDiffExecutionFailed = "oasdiff_execution_failed";
    public const string ContractDiffFailed = "contract_diff_failed";

    public const string ImageManifestInvalid = "image_manifest_invalid";
    public const string PackageManifestInvalid = "package_manifest_invalid";
    public const string ArtifactSymlinkRejected = "artifact_manifest_symlink_rejected";
    public const string ArtifactExtraFileRejected = "artifact_unexpected_file_rejected";
    public const string ArtifactSizeCeilingExceeded = "artifact_size_ceiling_exceeded";
    public const string ArtifactDigestMismatch = "artifact_digest_mismatch";
    public const string ArtifactMissing = "artifact_missing";

    public const string TagNotAnnotated = "git_tag_not_annotated";
    public const string TagSignatureInvalid = "git_tag_signature_invalid";
    public const string TagTargetMismatch = "git_tag_target_mismatch";
    public const string ChecksumSignatureInvalid = "checksum_signature_invalid";
    public const string ChecksumSignatureMissing = "checksum_signature_missing";
    public const string ChangelogOutOfSync = "public_changelog_out_of_sync";
    public const string ChangelogLayoutInvalid = "public_changelog_layout_invalid";
    public const string ChangelogUnavailable = "public_changelog_unavailable";
    public const string ChangelogChanged = "public_changelog_changed";
    public const string ChangelogPartial = "public_changelog_partial";
}
