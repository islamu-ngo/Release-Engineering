#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C
shopt -s nullglob dotglob

fail() { printf 'sign-and-attest: %s\n' "$1" >&2; exit 1; }

[[ $GITHUB_REF_TYPE == tag && $GITHUB_REF == "refs/tags/$GITHUB_REF_NAME" &&
   $GITHUB_WORKFLOW_REF == "$GITHUB_REPOSITORY/.github/workflows/release.yml@$GITHUB_REF" ]] ||
    fail 'Expected the caller release.yml at the release tag'

[[ -d $DIRECTORY && ! -L ${DIRECTORY%/} ]] || fail 'Expected a sealed directory'
cd -P -- "$DIRECTORY"
manifest=release-artifact-manifest.v1.json
packages=release-packages.v1.json
images=release-images.v1.json
work=$(mktemp -d "${RUNNER_TEMP:?}/sign.XXXXXXXX")
[[ $work != "$PWD/"* && $work != *[[:cntrl:]]* ]] || fail 'Expected external runner temporary storage'

# Never feed downloaded checksum names to a filesystem command. Enumerate the
# directory instead, retaining only the metadata needed by subsequent steps.
for name in *; do
    [[ -f $name && ! -L $name && $name != *[!a-zA-Z0-9._+~-]* && $name != -* ]] ||
        fail 'Expected flat regular release files'
    case "$name" in
        SHA256SUMS.sig|SHA256SUMS.sigstore.json) fail 'Expected unsigned release files' ;;
        SHA256SUMS) cp -- "$name" "$work/"; continue ;;
        "$manifest"|"$packages"|"$images"|"$SUBJECT.cdx.json")
            digest=$(tee "$work/$name" < "$name" | sha256sum) ;;
        *) digest=$(sha256sum < "$name") ;;
    esac
    printf '%s  %s\n' "${digest%% *}" "$name" >> "$work/actual"
    if [[ $name != "$manifest" ]]; then
        printf '%s\t%s\t%s\n' "$name" "${digest%% *}" "$(stat -c %s -- "$name")" >> "$work/inventory"
    fi
done
cd "$work"
cmp -- SHA256SUMS actual || fail 'Noncanonical checksums, changed bytes or unexpected files'

jq -se --rawfile inventory inventory '
    def semver:
        "(0|[1-9][0-9]*)" as $n |
        "(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][A-Za-z0-9-]*)" as $p |
        test("\\A\($n)\\.\($n)\\.\($n)(?:-\($p)(?:\\.\($p))*)?(?:\\+[A-Za-z0-9-]+(?:\\.[A-Za-z0-9-]+)*)?\\z");
    length == 1 and (.[0] |
        .schemaVersion == 1 and .repositorySlug == env.GITHUB_REPOSITORY and
        .commitOid == env.GITHUB_SHA and .tagName == env.GITHUB_REF_NAME and
        .tagName == ("v" + .version) and (.version | semver) and
        (.artifacts | type == "array") and
        all(.artifacts[]; (.tier == "metadata" or .tier == "binary") and
            (.fileName | type == "string") and (.sha256 | type == "string") and
            (.sizeBytes | type == "number")) and
        ([.artifacts[] | [.fileName,.sha256,.sizeBytes] | @tsv] == ($inventory | split("\n")[:-1])) and
        ([.artifacts[] | select(.tier == "metadata").fileName] as $metadata |
            (["contract-diff.v1.json","release-context.v1.json","release-notes.md","release-rendering-context.v1.json"] - $metadata) == [])
    )' "$manifest" >/dev/null || fail 'Release identity or artifact inventory mismatch'

case "$SUBJECT" in
    files)
        # The canonical file does not (and cannot) list its own digest.
        sha256sum SHA256SUMS >> actual
        printf 'mode=files\nchecksums=%s/actual\n' "$work"
        ;;
    *@*)
        jq -se --arg ref "$SUBJECT" '
            length == 1 and (.[0] |
                .schemaVersion == 1 and .commitOid == env.GITHUB_SHA and
                ("v" + .version) == env.GITHUB_REF_NAME and
                ($ref | test("\\A[a-z0-9][a-z0-9.-]*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)+@sha256:[a-f0-9]{64}\\z")) and
                (.images | type == "array") and
                all(.images[]; .canonicalReferences | type == "array") and
                ([.images[] | .digest as $digest | .canonicalReferences[] |
                    select(. == $ref) | $digest] == [($ref | split("@")[1])])
            )' "$images" >/dev/null || fail 'Expected a declared immutable image reference'
        printf 'mode=image\nname=%s\ndigest=%s\n' "${SUBJECT%@*}" "${SUBJECT#*@}"
        ;;
    *)
        digest=$(jq -ser --arg name "$SUBJECT" --slurpfile seal "$manifest" '
            select(length == 1) | .[0] |
            select(.schemaVersion == 1 and .commitOid == env.GITHUB_SHA and
                ("v" + .version) == env.GITHUB_REF_NAME and (.packages | type == "array")) |
            [.packages[] | select(.fileName == $name)] | select(length == 1) | .[0] as $pkg |
            select($pkg.sbomFileName == ($name + ".cdx.json")) |
            select(any($seal[0].artifacts[]; .tier == "binary" and .fileName == $name and
                .sha256 == $pkg.sha256 and .sizeBytes == $pkg.sizeBytes)) |
            select(any($seal[0].artifacts[]; .tier == "metadata" and .fileName == $pkg.sbomFileName and
                .sha256 == $pkg.sbomSha256 and .sizeBytes == $pkg.sbomSizeBytes)) |
            $pkg.sha256' "$packages") || fail 'Expected a sealed package and its paired SBOM'
        jq -se 'length == 1 and .[0].bomFormat == "CycloneDX"' "$SUBJECT.cdx.json" >/dev/null ||
            fail 'Expected a CycloneDX predicate'
        printf 'mode=package\nname=%s\ndigest=sha256:%s\nsbom=%s/%s.cdx.json\n' "$SUBJECT" "$digest" "$work" "$SUBJECT"
        ;;
esac >> "$GITHUB_OUTPUT"
printf 'work=%s\n' "$work" >> "$GITHUB_OUTPUT"
