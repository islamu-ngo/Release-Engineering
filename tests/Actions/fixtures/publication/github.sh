#!/usr/bin/env bash
# Offline GitHub transport. Persist uploaded bytes independently of the source.
set -euo pipefail
: "${state:?}" "${scenario:?}"
method=GET
while (( $# > 1 )); do
    case $1 in
        -X) method=$2; shift ;;
        --data-binary) data=$2; shift ;;
        -H|--proto|--connect-timeout|--max-time|-T) shift ;;
    esac
    shift
done
route=${1#*/repos/example/project/}
if [[ $method != GET ]]; then echo "$method $route" >> "$state/writes"; fi
case "$method $route" in
    "GET git/ref/tags/$TAG")
        oid=$TAG_OBJECT
        if [[ $scenario == moved && -s $state/downloads ]]; then oid=$COMMIT; fi
        printf '{"ref":"refs/tags/%s","object":{"type":"tag","sha":"%s"}}' "$TAG" "$oid" ;;
    "GET git/tags/$TAG_OBJECT")
        printf '{"sha":"%s","tag":"%s","object":{"type":"commit","sha":"%s"}}' "$TAG_OBJECT" "$TAG" "$COMMIT" ;;
    "GET releases?"*)
        [[ $scenario != unavailable ]] || exit 22
        if [[ $scenario == collision && $route == *page=1 ]]; then
            jq -n '[range(100)|{tag_name:"unrelated"}]'
        elif [[ $scenario == collision ]]; then
            jq '[.draft=false]' "$state/release"
        elif [[ -f $state/release ]]; then jq '[.]' "$state/release"
        else echo '[]'; fi ;;
    "POST releases")
        jq '.id=42' "${data#@}" > "$state/release"
        cat "$state/release" ;;
    "GET releases/42")
        case $scenario in
            wrong-tag) jq '.tag_name="v2.0.0"' "$state/release" ;;
            wrong-flag) jq '.prerelease=false' "$state/release" ;;
            *) cat "$state/release" ;;
        esac ;;
    "POST releases/42/assets?name="*)
        name=${route##*=}
        cat > "$state/$name"
        id=$(wc -l < "$state/assets")
        jq -cn --arg name "$name" --argjson size "$(stat -c %s "$state/$name")" \
            --argjson id "$((id+1))" '{id:$id,name:$name,state:"uploaded",size:$size}' |
            tee -a "$state/assets" ;;
    "GET releases/42/assets?"*)
        case $scenario in
            missing) jq -s '.[1:]' "$state/assets" ;;
            extra) jq -s '.+[{id:99,name:"unexpected",state:"uploaded",size:1}]' "$state/assets" ;;
            replaced)
                if [[ -s $state/downloads ]]; then jq -s '.[0].id=999' "$state/assets"
                else jq -s . "$state/assets"; fi ;;
            *) jq -s . "$state/assets" ;;
        esac ;;
    "GET releases/assets/"*)
        name=$(jq -r --argjson id "${route##*/}" 'select(.id==$id)|.name' "$state/assets")
        echo "$name" >> "$state/downloads"
        if [[ $scenario == "tamper-$name" ]]; then printf 'corrupt'; else cat "$state/$name"; fi ;;
    "PATCH releases/42")
        if [[ $data == @* ]]; then cp "${data#@}" "$state/patch"
        else printf '%s' "$data" > "$state/patch"; fi
        jq -s '.[0]*.[1]' "$state/release" "$state/patch" > "$state/updated"
        mv "$state/updated" "$state/release"
        cat "$state/release" ;;
    "GET commits/"*)
        [[ $scenario != outage ]] || exit 22
        case ${route##*/} in
            a*|b*) login=Sample-Dev ;;
            c*) login=private@example.invalid ;;
            d*) login=$'injected\n' ;;
            *) exit 99 ;;
        esac
        jq -n --arg login "$login" --arg oid "${route##*/}" \
            '{sha:$oid,author:{type:"User",login:$login},commit:{author:{email:"secret@example.invalid"}}}' ;;
    *) echo "Unexpected request $route" >&2; exit 99 ;;
esac
