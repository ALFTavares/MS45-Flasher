# Contributing

## Which repository

Work happens on the fork, [ALFTavares/MS45-Flasher](https://github.com/ALFTavares/MS45-Flasher). The original project, [terraphantm/MS45-Flasher](https://github.com/terraphantm/MS45-Flasher), belongs to someone else: never commit, push, open pull requests or otherwise change anything there.

In a local clone that has both as remotes, the fork is `fork` (local `master` tracks `fork/master`) and the original is `origin`. Fetching from `origin` to compare is fine, but turn off pushing to it so a mistake can't reach it:

```
git remote set-url --push origin DISABLED
```

The `gh` CLI picks the original project by default in such a clone, so pass `--repo ALFTavares/MS45-Flasher` to `gh` commands.

## Branch rules

`master` on the fork is protected by a GitHub ruleset called **Protect master**:

| Rule | What it means |
| --- | --- |
| Pull request required | Changes reach `master` only by merging a pull request. No approving review is required, so you can merge your own. |
| No force-pushes | `master`'s history can't be rewritten. |
| No deletion | `master` can't be deleted. |
| No bypass | The rules apply to everyone, including the repository owner. |

Collaborators have write access: they can push branches and open and merge pull requests, but not change these rules. The owner can change them under the repository's **Settings → Rules → Rulesets**.

## Workflow

1. Update `master`: `git switch master && git pull fork master`
2. Make a branch: `git switch -c <short-description>`
3. Commit, then push the branch to the fork: `git push -u fork <short-description>`
4. Open a pull request into the fork's `master`: `gh pr create --repo ALFTavares/MS45-Flasher --base master`
5. Merge it once it's ready, then delete the branch.

Run `dotnet test "MS45 Flasher.sln"` before opening the pull request. Passing tests are not a substitute for testing on a car when a change touches flash addresses, checksums or signing (see the [project README](../README.md) and `CLAUDE.md`).
