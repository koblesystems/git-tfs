# graft

The `graft` command finds TFS merge changesets that were fetched while branch
handling was disabled and can add the missing merge parent back to the local Git
graph.

By default, the command is a dry run:

    git tfs graft

To create reversible Git replace refs:

    git tfs graft --replace

To inspect only specific git-tfs remotes:

    git tfs graft branch-a branch-b

Options:

    --dry-run   Report candidate grafts without changing git refs. This is the default.
    --replace   Create reversible git replace --graft refs for candidate grafts.
    --force     Overwrite existing replace refs when using --replace.
    --scan-all  Ask TFS about every local git-tfs changeset, not only commits with
                omitted-parent notes.

The replace refs created by `--replace` are local and reversible. Inspect the
result with normal Git commands such as `git log --graph --all`. Remove a replace
ref with:

    git replace -d <commit>

