# Contribution and Versioning

## Versioning

See [Version ADR](ArchitecturalDecisionRecord/Phase2/005-Versioning.md) for an explanation of Atlas versioning.

---

Atlas follows semantic versioning:

`major.minor.patch`

* major = large new feature sets, breaking changes to existing interfaces or features
* minor = small features, minor tweaks to application logic
* patch = bugfixes, small documentation improvements

Only the *public interface* of ATLAS is versioned in code. In practice, this means these projects within this solution:

* `Atlas.Functions.PublicApi`
  * The public HTTP interface that consumers should use for all HTTP requests to ATLAS
* `Atlas.*.Client.Models`
  * All client models expected to be needed by external consumers are within these projects.
* `Atlas.DonorImport.FileSchema.Models`
  * Models that represent the donor import file schema.
* `Atlas.Common.Public.Models`
  * All models referenced by API projects and other Atlas components.

All the above projects are versioned in-step with the public API.

### How the version is set

`version.json` holds the version. The `<VersionPrefix>` of every project above must have the same value.

* **Release candidates (`rc/x.y.0`):** when an `rc/` branch is created, the workflow `post_release_candidate_branch_creation.yml` bumps the minor version on `master`, in `version.json` and in every `<VersionPrefix>`. For example, creating `rc/4.1.0` moves `master` from 4.1.0 to 4.2.0. So `master` always has the version of the next release candidate.
  * The workflow pushes to `master` as the `release-cascade-bot` GitHub App, because the `master` ruleset accepts no direct pushes from anyone else.
  * If the workflow fails, it opens a GitHub issue and assigns it to the person who created the branch. To fix it, run the workflow again by hand (Actions > Post Release Candidate Branch Creation > Run workflow, with `dry_run` unchecked), or bump the version on `master` in a pull request.
  * To test the workflow without changing `master`, run it by hand with `dry_run` checked (the default). It shows the bump commit, but does not push it.
* **Hotfixes (`hotfix/x.y.z`):** no workflow sets the version. The first fix PR into a new hotfix branch sets the patch version by hand, in `version.json` and in every `<VersionPrefix>`, and adds a changelog entry under that version.
* **Feature and fix PRs:** do not change the version. Add changelog entries under the current version of the target branch.

When a hotfix or rc branch is merged down into a later branch (see [Cascade Merge Release Branches](.github/workflows/cascade_merge_release_branches.yml)), the version lines usually conflict. Keep the version of the target branch. The merge does not always conflict: if only the source branch changed its version since the two branches last met, git takes that version into the target branch with no conflict. Then the target branch needs a PR that sets its version back (this happened in ATL-667). The check below finds it.

### Checking the version of a release branch

The Atlas Build pipeline ([build-pipeline.yml](build-pipeline.yml), job `Check Release Branch Version`) checks that the version of a release branch matches its name. On `rc/x.y.z` and `hotfix/x.y.z`, `version.json` and every `<VersionPrefix>` must be `x.y.z`. If not, the build fails, with an error for each wrong file.

* A pull request build checks the merge result against the name of the target branch. So a PR into `rc/x.y.z` or `hotfix/x.y.z` that brings another version cannot be merged. This happens most often when the PR branch was cut from `master`, not from the target branch.
* A build of the branch itself (after a push or a cascade merge) checks the branch.
* Builds of `master` and of feature branches do not check the version.

The check matters because the release pipeline names the `released/` tags after this version, and the tag `released/wmda/x.y.z` deletes the branches `rc/x.y.z` and `hotfix/x.y.z`. A wrong version gives the wrong tag, and can delete the wrong branch.

A new hotfix branch has the version of the release that it was cut from, until its first fix PR sets the patch version. So the build of the new branch fails until then. This is expected. The first fix PR passes, because it sets the version.

To run the check locally, from the root of the repository: `bash build/check_release_branch_version.sh rc/x.y.z`.

## Releases

Atlas has no central host, so it is expected that any registry running a copy of the Atlas application will manage their own release pipeline.

From a centralised perspective, Atlas is not released as an application, nor published to a package feed as a code library.

Instead, stable versions of Atlas will be tagged in the following format:

`stable/x.y.z`, where `x.y.z` is the [version](#versioning) of Atlas.

Maintainers of Atlas instances should aim to only deploy from the `stable` tag - other commits may exist on the `master` git branch, but will not have been fully tested or signed off.

In order to "release" code in this manner, someone at Anthony Nolan should sign off on a batch of changes to be released.

This sign-off process should involve ensuring:

* All automated tests have passed.
* Manual testing of the algorithm has been performed, if deemed necessary.
* If algorithmic logic has changed, an expert in the field of HLA matching must sign off the algorithmic changes.
* Documentation has been updated as appropriate, notably:
    * [Feature CHANGELOG](./Atlas.Functions.PublicApi/CHANGELOG_Atlas.md)
    * [Client CHANGELOG](./Atlas.Client.Models/CHANGELOG_Client.md)
    * Database changelogs (see invidivudal `.Data` projects)

### Other Tags
* The `unverified/x.y.z` tag will be used occasionally to manage the release of versions to non-production environments.
* The `released/an/x.y.z` and `released/wmda/x.y.z` tags are applied automatically by the release pipeline when version `x.y.z` is successfully deployed to Anthony Nolan's LIVE and WMDA's LIVE environments respectively. Each is created once per version and never moved, so these tags are only meaningful as long as a version number is never redeployed with different code (i.e. version bumps happen before every deploy, as semver already requires).
* When `released/wmda/x.y.z` is pushed, the workflow [Delete Deployed Release Candidate Branch](.github/workflows/delete_rc_on_release.yml) deletes the `rc/x.y.z` or `hotfix/x.y.z` branch of that version. A later hotfix of that version is cut from the `released/wmda/x.y.z` tag, e.g. `hotfix/4.0.1` from `released/wmda/4.0.0`.

## Contributing

To contribute to Atlas, the following steps should be taken: 

1. Ensure there is [an appropriate Github Issue](https://github.com/Anthony-Nolan/Atlas/issues) for the change being made - if one does not exist, please create one with a description of why the change is necessary, using the templates provided.
2. Fork the repository, and make any code changes on a branch of your fork.
3. Ensure commit messages are prefixed with the GitHub issue # and follow [semantic commit messaging](https://seesparkbox.com/foundry/semantic_commit_messages).
  - Examples:
  - `chore: #12: add new component to build script`
  - `docs: #23: explain HLA nomenclature`
  - `feature: #34: add match prediction`
  - `fix: #45: fix null reference`
  - `refactor: #56: extract helper class for locus selection`
  - `style: #67: convert tabs to spaces`
  - `test: #78: add validation tests for new feature`
  - `review: #89: review markups`
3. Create a Github Pull Request from your fork branch to the master branch of this repository.
4. All code changes will then be reviewed by a code owner before they can be merged into the master branch.
   The build pipeline does not run for pull requests from forks. After the review, a code owner pushes the changes to a branch in this
   repository so that the build and tests run on them (see [System Tests](README_Deployment.md#system-tests)).
5. If any testing fails post-merge, you may be asked by a repository owner to assist in fixes, as required.  

### Dependabot
[Dependabot](.github/dependabot.yml) checks the GitHub Actions used in `.github/workflows/` once a month, and opens one grouped pull request against `master` when any of them has a new version. It does not check NuGet packages for new versions (only for security updates), and it does not update the workflow copies on `rc/` or `hotfix/` branches.

Dependabot's pull request titles can't include a Jira ticket ID, so whoever merges one should edit the squash commit message to `<type>: ATL-###: <description>`, e.g. `chore: ATL-86: bump GitHub Actions`.
