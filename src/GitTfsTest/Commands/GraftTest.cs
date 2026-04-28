using GitTfs.Commands;
using GitTfs.Core;
using GitTfs.Core.TfsInterop;
using Moq;
using StructureMap.AutoMocking;
using Xunit;

namespace GitTfs.Test.Commands
{
    public class GraftTest : BaseTest
    {
        private readonly MoqAutoMocker<Graft> mocks;
        private readonly Mock<IGitRepository> repository;
        private readonly Mock<IGitTfsRemote> remote;
        private readonly Mock<ITfsHelper> tfs;

        public GraftTest()
        {
            mocks = new MoqAutoMocker<Graft>();
            var globals = mocks.Get<Globals>();
            Mock.Get(globals).SetupAllProperties();

            repository = Mock.Get(mocks.Get<IGitRepository>()).SetupAllProperties();
            globals.Repository = repository.Object;

            tfs = new Mock<ITfsHelper>();
            remote = new Mock<IGitTfsRemote>();
            remote.SetupGet(r => r.Id).Returns("branch-a");
            remote.SetupGet(r => r.TfsRepositoryPath).Returns("$/Project/BranchA");
            remote.SetupGet(r => r.Tfs).Returns(tfs.Object);
        }

        [Fact]
        public void ShouldReportCandidateWithoutCreatingGraftByDefault()
        {
            SetupCandidate();

            Assert.Equal(GitTfsExitCodes.OK, mocks.ClassUnderTest.Run());

            repository.Verify(r => r.CreateGraft(It.IsAny<string>(), It.IsAny<IEnumerable<string>>(), It.IsAny<bool>()), Times.Never);
        }

        [Fact]
        public void ShouldCreateReplaceGraftWhenReplaceIsRequested()
        {
            SetupCandidate();
            mocks.ClassUnderTest.Replace = true;

            Assert.Equal(GitTfsExitCodes.OK, mocks.ClassUnderTest.Run());

            repository.Verify(r => r.CreateGraft("merge-sha", It.Is<IEnumerable<string>>(parents => parents.SequenceEqual(new[] { "main-parent-sha", "merge-parent-sha" })), false), Times.Once);
        }

        private void SetupCandidate()
        {
            repository.Setup(r => r.GetAllTfsCommits()).Returns(new[]
            {
                new TfsChangesetInfo { ChangesetId = 100, GitCommit = "merge-parent-sha", Remote = remote.Object },
                new TfsChangesetInfo { ChangesetId = 200, GitCommit = "merge-sha", Remote = remote.Object, OmittedParentBranch = ";C200" }
            });
            repository.Setup(r => r.HasParent("merge-sha", "merge-parent-sha")).Returns(false);
            repository.Setup(r => r.GetParentCommitHashes("merge-sha")).Returns(new[] { "main-parent-sha" });

            tfs.Setup(t => t.FindMergeChangesetParent("$/Project/BranchA", 200, remote.Object)).Returns(100);
        }
    }
}
