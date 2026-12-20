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

# A matrix leg sees only one subject. Check both complete catalogs before
# exposing any outputs, including on the files leg. Catalogs may be absent.
catalogs=()
for catalog in packages images; do
    if [[ -f ${!catalog} ]]; then
        catalogs+=(--slurpfile "$catalog" "${!catalog}")
    else
        catalogs+=(--argjson "$catalog" null)
    fi
done
digest=$(jq -ser --rawfile inventory inventory "${catalogs[@]}" '
    def semver:
        "(0|[1-9][0-9]*)" as $n |
        "(?:0|[1-9][0-9]*|[0-9]*[A-Za-z-][A-Za-z0-9-]*)" as $p |
        test("\\A\($n)\\.\($n)\\.\($n)(?:-\($p)(?:\\.\($p))*)?(?:\\+[A-Za-z0-9-]+(?:\\.[A-Za-z0-9-]+)*)?\\z");
    def catalog($docs; $key):
        if $docs == null then []
        elif ($docs | length) == 1 and ($docs[0] |
            .schemaVersion == 1 and .commitOid == env.GITHUB_SHA and
            ("v" + .version) == env.GITHUB_REF_NAME and (.[$key] | type == "array"))
        then $docs[0][$key]
        else error("Invalid release catalog") end;
    def claims:
        [.fileName,"binary",.sha256,.sizeBytes],
        (if .sbomFileName == null and .sbomSha256 == null and .sbomSizeBytes == null then empty
         elif .sbomFileName == (.fileName + ".cdx.json") then
            [.sbomFileName,"metadata",.sbomSha256,.sbomSizeBytes]
         else error("Invalid SBOM pair") end);
    def references:
        .digest as $digest |
        if (.canonicalReferences | type == "array" and length > 0) then
            .canonicalReferences[] |
            if test("\\A[a-z0-9][a-z0-9.-]*(?:/[a-z0-9]+(?:(?:[._]|__|-+)[a-z0-9]+)*)+@sha256:[a-f0-9]{64}\\z")
                and (split("@")[1] == $digest)
            then . else error("Invalid immutable image reference") end
        else error("Missing image references") end;
    select(length == 1) | .[0] |
    select(
        .schemaVersion == 1 and .repositorySlug == env.GITHUB_REPOSITORY and
        .commitOid == env.GITHUB_SHA and .tagName == env.GITHUB_REF_NAME and
        .tagName == ("v" + .version) and (.version | semver) and
        (.artifacts | type == "array") and
        all(.artifacts[]; (.tier == "metadata" or .tier == "binary") and
            (.fileName | type == "string") and (.sha256 | type == "string") and
            (.sizeBytes | type == "number")) and
        ([.artifacts[] | [.fileName,.sha256,.sizeBytes] | @tsv] == ($inventory | split("\n")[:-1]))
    ) |
    catalog($packages; "packages") as $pkgs |
    catalog($images; "images") as $imgs |
    ["contract-diff.v1.json","release-context.v1.json","release-notes.md","release-rendering-context.v1.json",
        ($packagePath | select($packages != null)), ($imagePath | select($images != null))] as $metadata |
    [.artifacts[] | select(.tier == "metadata").fileName] as $names |
    select(($metadata - $names) == []) |
    [.artifacts[] | select(.fileName as $name | $metadata | index($name) == null) |
        [.fileName,.tier,.sha256,.sizeBytes]] as $sealed |
    select($sealed == ([$pkgs[] | claims] | sort)) |
    [$imgs[] | references] as $refs |
    select(($refs | unique | length) == ($refs | length)) |
    if env.SUBJECT == "files" or ($refs | index(env.SUBJECT) != null) then "verified"
    else $pkgs[] | select(.fileName == env.SUBJECT and .sbomFileName != null) | .sha256 end
    ' --arg packagePath "$packages" --arg imagePath "$images" "$manifest") ||
    fail 'Release identity, inventory or signing subject mismatch'

case "$SUBJECT" in
    files)
        # The canonical file does not (and cannot) list its own digest.
        sha256sum SHA256SUMS >> actual
        printf 'mode=files\nchecksums=%s/actual\n' "$work"
        ;;
    *@*)
        printf 'mode=image\nname=%s\ndigest=%s\n' "${SUBJECT%@*}" "${SUBJECT#*@}"
        ;;
    *)
        jq -se 'length == 1 and .[0].bomFormat == "CycloneDX"' "$SUBJECT.cdx.json" >/dev/null ||
            fail 'Expected a CycloneDX predicate'
        printf 'mode=package\nname=%s\ndigest=sha256:%s\nsbom=%s/%s.cdx.json\n' "$SUBJECT" "$digest" "$work" "$SUBJECT"
        ;;
esac >> "$GITHUB_OUTPUT"
printf 'work=%s\n' "$work" >> "$GITHUB_OUTPUT"
