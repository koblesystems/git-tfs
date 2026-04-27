using GitTfs.Commands;
using GitTfs.Core;

using Moq;

using Xunit;

namespace GitTfs.Test.Commands
{
    public class FetchTest : BaseTest
    {
        [Fact]
        public void ShouldContinueFetchingWhenARenameChangesetNeedsContinuation()
        {
            var globals = new Globals { GitDir = "." };
            var fetch = new TestableFetch(globals);
            var repository = new Mock<IGitRepository>();
            repository.SetupGet(r => r.IsBare).Returns(false);
            repository.Setup(r => r.GetConfig(GitTfsConstants.ExportMetadatasConfigKey)).Returns((string)null);

            var remote = new Mock<IGitTfsRemote>();
            remote.SetupGet(r => r.Repository).Returns(repository.Object);

            var renameFetchResult = new GitTfsRemote.FetchResult
            {
                IsSuccess = true,
                IsProcessingRenameChangeset = true,
                LastParentCommitBeforeRename = "parent-before-rename"
            };
            var completedFetchResult = new GitTfsRemote.FetchResult { IsSuccess = true };
            var renameResults = new List<IRenameResult>();

            remote.Setup(r => r.Fetch(false, -1, It.IsAny<IRenameResult>()))
                .Callback<bool, int, IRenameResult>((stopOnFailMergeCommit, lastChangesetIdToFetch, renameResult) =>
                    renameResults.Add(renameResult))
                .Returns(() => renameResults.Count == 1 ? renameFetchResult : completedFetchResult);

            fetch.DoFetchForTest(remote.Object, false);

            Assert.Equal(2, renameResults.Count);
            Assert.Null(renameResults[0]);
            Assert.Same(renameFetchResult, renameResults[1]);
        }

        private class TestableFetch : Fetch
        {
            public TestableFetch(Globals globals)
                : base(globals, null, new RemoteOptions(), null)
            {
            }

            public void DoFetchForTest(IGitTfsRemote remote, bool stopOnFailMergeCommit)
            {
                DoFetch(remote, stopOnFailMergeCommit);
            }
        }
    }
}
