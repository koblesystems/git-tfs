using System.ComponentModel;
using System.Diagnostics;
using NDesk.Options;
using StructureMap;
using GitTfs.Core;

namespace GitTfs.Commands
{
    [Pluggable("graft")]
    [Description("graft [options] [tfs-remote-id]...\n   ex: git tfs graft\n       git tfs graft --replace\n       git tfs graft --replace --force")]
    [RequiresValidGitRepository]
    public class Graft : GitTfsCommand
    {
        private readonly Globals _globals;

        public Graft(Globals globals)
        {
            _globals = globals;
        }

        public bool Replace { get; set; }
        public bool Force { get; set; }
        public bool ScanAll { get; set; }

        public OptionSet OptionSet => new OptionSet
        {
            { "dry-run", "Report candidate grafts without changing git refs. This is the default.", v => Replace = false },
            { "replace", "Create reversible git replace --graft refs for candidate grafts.", v => Replace = v != null },
            { "force", "Overwrite existing replace refs when using --replace.", v => Force = v != null },
            { "scan-all", "Ask TFS about every local git-tfs changeset, not only commits with omitted-parent notes.", v => ScanAll = v != null }
        };

        public int Run(params string[] args)
        {
            var candidates = FindCandidates(args).ToList();
            if (candidates.Count == 0)
            {
                Trace.TraceInformation("No graft candidates found.");
                return GitTfsExitCodes.OK;
            }

            foreach (var candidate in candidates)
            {
                Trace.TraceInformation("C{0} {1} can be grafted to merge parent C{2} {3}",
                    candidate.ChangesetId,
                    candidate.CommitSha,
                    candidate.ParentChangesetId,
                    candidate.ParentCommitSha);

                if (Replace)
                    _globals.Repository.CreateGraft(candidate.CommitSha, candidate.ParentShasAfterGraft, Force);
            }

            Trace.TraceInformation(Replace
                ? "Created {0} git replace graft(s)."
                : "Found {0} graft candidate(s). Re-run with --replace to create reversible git replace grafts.",
                candidates.Count);
            return GitTfsExitCodes.OK;
        }

        private IEnumerable<GraftCandidate> FindCandidates(IList<string> remoteIds)
        {
            var selectedRemoteIds = new HashSet<string>(remoteIds ?? Enumerable.Empty<string>(), StringComparer.InvariantCultureIgnoreCase);
            var tfsCommits = _globals.Repository.GetAllTfsCommits()
                .Where(c => selectedRemoteIds.Count == 0 || selectedRemoteIds.Contains(c.Remote.Id))
                .ToList();
            var commitsByChangeset = BuildChangesetMap(tfsCommits);

            foreach (var tfsCommit in tfsCommits.OrderBy(c => c.ChangesetId))
            {
                if (!ScanAll && string.IsNullOrWhiteSpace(tfsCommit.OmittedParentBranch))
                    continue;

                var remote = tfsCommit.Remote;
                var parentChangesetId = remote.Tfs.FindMergeChangesetParent(remote.TfsRepositoryPath, tfsCommit.ChangesetId, remote);
                if (parentChangesetId < 1)
                {
                    if (ScanAll)
                        Trace.TraceInformation("warning: skipping C{0}; TFS did not report a merge parent.", tfsCommit.ChangesetId);
                    continue;
                }

                string parentCommitSha;
                if (!commitsByChangeset.TryGetValue(parentChangesetId, out parentCommitSha))
                {
                    Trace.TraceInformation("warning: skipping C{0}; merge parent C{1} is not available locally.",
                        tfsCommit.ChangesetId,
                        parentChangesetId);
                    continue;
                }

                if (_globals.Repository.HasParent(tfsCommit.GitCommit, parentCommitSha))
                    continue;

                var parentShasAfterGraft = _globals.Repository.GetParentCommitHashes(tfsCommit.GitCommit)
                    .Concat(new[] { parentCommitSha })
                    .Distinct()
                    .ToList();
                yield return new GraftCandidate(tfsCommit.ChangesetId, tfsCommit.GitCommit, parentChangesetId, parentCommitSha, parentShasAfterGraft);
            }
        }

        private static Dictionary<int, string> BuildChangesetMap(IEnumerable<TfsChangesetInfo> tfsCommits)
        {
            var commitsByChangeset = new Dictionary<int, string>();
            foreach (var tfsCommit in tfsCommits)
            {
                if (!commitsByChangeset.ContainsKey(tfsCommit.ChangesetId))
                    commitsByChangeset.Add(tfsCommit.ChangesetId, tfsCommit.GitCommit);
            }
            return commitsByChangeset;
        }

        private class GraftCandidate
        {
            public GraftCandidate(int changesetId, string commitSha, int parentChangesetId, string parentCommitSha, IList<string> parentShasAfterGraft)
            {
                ChangesetId = changesetId;
                CommitSha = commitSha;
                ParentChangesetId = parentChangesetId;
                ParentCommitSha = parentCommitSha;
                ParentShasAfterGraft = parentShasAfterGraft;
            }

            public int ChangesetId { get; }
            public string CommitSha { get; }
            public int ParentChangesetId { get; }
            public string ParentCommitSha { get; }
            public IList<string> ParentShasAfterGraft { get; }
        }
    }
}
