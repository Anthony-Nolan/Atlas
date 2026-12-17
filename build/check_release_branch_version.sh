#!/usr/bin/env bash
# Checks that the version of a release branch matches its name (ATL-668): on rc/x.y.z and hotfix/x.y.z, version.json
# and every <VersionPrefix> in a csproj must be x.y.z. The release pipeline names its released/ tags after this
# version, and delete_rc_on_release.yml deletes the branch named after a released/wmda/ tag, so a wrong version
# can tag the wrong version and delete the wrong branch.
#
# Usage: check_release_branch_version.sh [branch]
# Without an argument, the branch comes from the Azure DevOps build: the target branch of a pull request build
# (so the check runs on the merge result), or else the built branch. Any branch other than rc/x.y.z or
# hotfix/x.y.z passes without a check.
# Run it from the root of the repository.

set -euo pipefail

branch="${1:-}"
if [[ -z "$branch" ]]; then
  if [[ "${BUILD_REASON:-}" == "PullRequest" ]]; then
    branch="${SYSTEM_PULLREQUEST_TARGETBRANCH:-}"
  else
    branch="${BUILD_SOURCEBRANCH:-}"
  fi
fi
branch="${branch#refs/heads/}"

if [[ ! "$branch" =~ ^(rc|hotfix)/([0-9]+\.[0-9]+\.[0-9]+)$ ]]; then
  echo "Branch '$branch' is not rc/x.y.z or hotfix/x.y.z - nothing to check."
  exit 0
fi
expected="${BASH_REMATCH[2]}"
echo "Branch $branch: expected version $expected"

errors=()

json_version="$(sed -n 's/.*"version"[[:space:]]*:[[:space:]]*"\([^"]*\)".*/\1/p' version.json | head -n 1)"
if [[ "$json_version" == "$expected" ]]; then
  echo "OK    version.json: $json_version"
else
  errors+=("version.json: found '${json_version}', expected '$expected'")
fi

csproj_count=0
while IFS= read -r csproj; do
  csproj_count=$((csproj_count + 1))
  found="$(sed -n 's:.*<VersionPrefix>\([^<]*\)</VersionPrefix>.*:\1:p' "$csproj" | head -n 1)"
  if [[ "$found" == "$expected" ]]; then
    echo "OK    $csproj: $found"
  else
    errors+=("$csproj: <VersionPrefix> found '$found', expected '$expected'")
  fi
done < <(git grep -l '<VersionPrefix>' -- '*.csproj')

if [[ $csproj_count -eq 0 ]]; then
  errors+=("no csproj has a <VersionPrefix>")
fi

if [[ ${#errors[@]} -gt 0 ]]; then
  for error in "${errors[@]}"; do
    echo "##vso[task.logissue type=error]$error"
  done
  echo "The version of $branch must be $expected. Set version.json and every <VersionPrefix> to $expected."
  echo "See README_Contribution_Versioning.md#checking-the-version-of-a-release-branch."
  exit 1
fi

echo "The version of $branch is $expected."
