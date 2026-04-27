using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using GitTfs.Core.TfsInterop;
using GitTfs.Util;

namespace GitTfs.Core
{
    public class PersistentTfsMetadataCache
    {
        private readonly string _cacheRoot;

        public PersistentTfsMetadataCache(string gitDir)
        {
            _cacheRoot = Path.Combine(gitDir, "git-tfs", "cache", "tfs-metadata");
        }

        public bool TryGetChangeset(int changesetId, IGitTfsRemote remote, IVersionControlServer versionControlServer, out CachedChangesetData changeset)
        {
            changeset = null;
            var path = ChangesetPath(changesetId);
            if (!File.Exists(path))
                return false;

            try
            {
                changeset = CachedChangesetData.Read(path, remote, versionControlServer);
                return true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to read cached TFS changeset " + changesetId + ": " + ex.Message);
                return false;
            }
        }

        public void StoreChangeset(IChangeset changeset, TfsChangesetInfo summary)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ChangesetPath(changeset.ChangesetId)));
                CachedChangesetData.FromChangeset(changeset, summary).Write(ChangesetPath(changeset.ChangesetId));
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to write cached TFS changeset " + changeset.ChangesetId + ": " + ex.Message);
            }
        }

        public void StoreChangeset(IChangeset changeset)
            => StoreChangeset(changeset, new TfsChangesetInfo { ChangesetId = changeset.ChangesetId });

        public bool TryGetHistory(string key, out int[] changesetIds)
        {
            changesetIds = null;
            var path = HistoryPath(key);
            if (!File.Exists(path))
                return false;

            try
            {
                changesetIds = File.ReadAllLines(path).Where(line => line.Length > 0).Select(int.Parse).ToArray();
                return true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to read cached TFS history: " + ex.Message);
                return false;
            }
        }

        public void StoreHistory(string key, IEnumerable<int> changesetIds)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(HistoryPath(key)));
                File.WriteAllLines(HistoryPath(key), changesetIds.Select(id => id.ToString()));
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to write cached TFS history: " + ex.Message);
            }
        }

        public bool TryGetRootBranches(string key, out IList<RootBranch> rootBranches)
        {
            rootBranches = null;
            var path = RootBranchPath(key);
            if (!File.Exists(path))
                return false;

            try
            {
                rootBranches = File.ReadAllLines(path).Where(line => line.Length > 0).Select(line =>
                {
                    var parts = line.Split('\t');
                    var root = new RootBranch(int.Parse(parts[0]), int.Parse(parts[1]), Decode(parts[2]));
                    root.IsRenamedBranch = bool.Parse(parts[3]);
                    return root;
                }).ToList();
                return true;
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to read cached TFS branch roots: " + ex.Message);
                return false;
            }
        }

        public void StoreRootBranches(string key, IEnumerable<RootBranch> rootBranches)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RootBranchPath(key)));
                File.WriteAllLines(RootBranchPath(key), rootBranches.Select(root =>
                    root.SourceBranchChangesetId + "\t" +
                    root.TargetBranchChangesetId + "\t" +
                    Encode(root.TfsBranchPath) + "\t" +
                    root.IsRenamedBranch));
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to write cached TFS branch roots: " + ex.Message);
            }
        }

        public bool TryGetRenamePath(int itemId, int previousChangeset, out string path)
        {
            path = null;
            var cachePath = RenamePath(itemId, previousChangeset);
            if (!File.Exists(cachePath))
                return false;
            path = Decode(File.ReadAllText(cachePath));
            return true;
        }

        public void StoreRenamePath(int itemId, int previousChangeset, string path)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RenamePath(itemId, previousChangeset)));
                File.WriteAllText(RenamePath(itemId, previousChangeset), Encode(path));
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to write cached TFS rename path: " + ex.Message);
            }
        }

        public IItem CreateCachedItem(int itemId, int changesetId, string path, IVersionControlServer versionControlServer)
            => new CachedItem(new CachedItemData
            {
                ItemId = itemId,
                ChangesetId = changesetId,
                ServerItem = path,
                ItemType = TfsItemType.File
            }, versionControlServer);

        public static string HistoryKey(string path, int startVersion, int lastVersion, int batchCount, bool byLots)
            => string.Join("\t", path, startVersion, lastVersion, batchCount, byLots);

        public static string RootBranchKey(string path, int lastChangesetIdToCheck, string parentPath)
            => string.Join("\t", path, lastChangesetIdToCheck, parentPath ?? string.Empty);

        private string ChangesetPath(int changesetId) => Path.Combine(_cacheRoot, "changesets", changesetId + ".tsv");
        private string HistoryPath(string key) => Path.Combine(_cacheRoot, "histories", Hash(key) + ".txt");
        private string RootBranchPath(string key) => Path.Combine(_cacheRoot, "branch-roots", Hash(key) + ".tsv");
        private string RenamePath(int itemId, int previousChangeset) => Path.Combine(_cacheRoot, "renames", itemId + "-" + previousChangeset + ".txt");

        private static string Hash(string value)
        {
            using (var sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(value))).Replace("-", string.Empty);
        }

        private static string Encode(string value) => Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
        private static string Decode(string value) => Encoding.UTF8.GetString(Convert.FromBase64String(value ?? string.Empty));

        public class CachedChangesetData
        {
            private IGitTfsRemote _remote;
            private IVersionControlServer _versionControlServer;

            public int ChangesetId { get; set; }
            public string Committer { get; set; }
            public DateTime CreationDate { get; set; }
            public string Comment { get; set; }
            public List<CachedChangeData> Changes { get; } = new List<CachedChangeData>();
            public List<TfsWorkitem> Workitems { get; } = new List<TfsWorkitem>();
            public List<TfsCheckinNote> CheckinNotes { get; } = new List<TfsCheckinNote>();
            public string PolicyOverrideComment { get; set; }

            public static CachedChangesetData FromChangeset(IChangeset changeset, TfsChangesetInfo summary)
            {
                var data = new CachedChangesetData
                {
                    ChangesetId = changeset.ChangesetId,
                    Committer = changeset.Committer,
                    CreationDate = changeset.CreationDate,
                    Comment = changeset.Comment,
                    PolicyOverrideComment = summary.PolicyOverrideComment
                };
                data.Changes.AddRange(changeset.Changes.Select(CachedChangeData.FromChange));
                data.Workitems.AddRange(summary.Workitems.Select(w => new TfsWorkitem { Id = w.Id, Title = w.Title, Url = w.Url }));
                data.CheckinNotes.AddRange(summary.CheckinNotes.Select(n => new TfsCheckinNote { Name = n.Name, Value = n.Value }));
                return data;
            }

            public static CachedChangesetData Read(string path, IGitTfsRemote remote, IVersionControlServer versionControlServer)
            {
                var data = new CachedChangesetData { _remote = remote, _versionControlServer = versionControlServer };
                foreach (var line in File.ReadLines(path))
                {
                    var parts = line.Split('\t');
                    if (parts[0] == "c")
                    {
                        data.ChangesetId = int.Parse(parts[1]);
                        data.Committer = Decode(parts[2]);
                        data.CreationDate = DateTime.FromBinary(long.Parse(parts[3]));
                        data.Comment = Decode(parts[4]);
                        data.PolicyOverrideComment = Decode(parts[5]);
                    }
                    else if (parts[0] == "ch")
                    {
                        data.Changes.Add(CachedChangeData.Read(parts));
                    }
                    else if (parts[0] == "w")
                    {
                        data.Workitems.Add(new TfsWorkitem { Id = int.Parse(parts[1]), Title = Decode(parts[2]), Url = Decode(parts[3]) });
                    }
                    else if (parts[0] == "n")
                    {
                        data.CheckinNotes.Add(new TfsCheckinNote { Name = Decode(parts[1]), Value = Decode(parts[2]) });
                    }
                }
                return data;
            }

            public void Write(string path)
            {
                var tempPath = path + ".tmp";
                using (var writer = new StreamWriter(tempPath))
                {
                    writer.WriteLine("c\t" + ChangesetId + "\t" + Encode(Committer) + "\t" + CreationDate.ToBinary() + "\t" + Encode(Comment) + "\t" + Encode(PolicyOverrideComment));
                    foreach (var change in Changes)
                        writer.WriteLine(change.Write());
                    foreach (var workitem in Workitems)
                        writer.WriteLine("w\t" + workitem.Id + "\t" + Encode(workitem.Title) + "\t" + Encode(workitem.Url));
                    foreach (var note in CheckinNotes)
                        writer.WriteLine("n\t" + Encode(note.Name) + "\t" + Encode(note.Value));
                }
                if (File.Exists(path))
                    File.Delete(path);
                File.Move(tempPath, path);
            }

            public IChangeset ToChangeset() => new CachedChangeset(this, _versionControlServer);

            public TfsChangesetInfo ToSummary()
            {
                return new TfsChangesetInfo
                {
                    ChangesetId = ChangesetId,
                    Remote = _remote,
                    Workitems = Workitems,
                    CheckinNotes = CheckinNotes,
                    PolicyOverrideComment = PolicyOverrideComment
                };
            }
        }

        public class CachedChangeData
        {
            public TfsChangeType ChangeType { get; set; }
            public CachedItemData Item { get; set; }

            public static CachedChangeData FromChange(IChange change)
                => new CachedChangeData { ChangeType = change.ChangeType, Item = CachedItemData.FromItem(change.Item) };

            public static CachedChangeData Read(string[] parts)
                => new CachedChangeData { ChangeType = (TfsChangeType)int.Parse(parts[1]), Item = CachedItemData.Read(parts.Skip(2).ToArray()) };

            public string Write() => "ch\t" + (int)ChangeType + "\t" + Item.Write();
        }

        public class CachedItemData
        {
            public int ChangesetId { get; set; }
            public string ServerItem { get; set; }
            public int DeletionId { get; set; }
            public TfsItemType ItemType { get; set; }
            public int ItemId { get; set; }
            public long ContentLength { get; set; }

            public static CachedItemData FromItem(IItem item)
            {
                return new CachedItemData
                {
                    ChangesetId = item.ChangesetId,
                    ServerItem = item.ServerItem,
                    DeletionId = item.DeletionId,
                    ItemType = item.ItemType,
                    ItemId = item.ItemId,
                    ContentLength = item.ContentLength
                };
            }

            public static CachedItemData Read(string[] parts)
            {
                return new CachedItemData
                {
                    ChangesetId = int.Parse(parts[0]),
                    ServerItem = Decode(parts[1]),
                    DeletionId = int.Parse(parts[2]),
                    ItemType = (TfsItemType)int.Parse(parts[3]),
                    ItemId = int.Parse(parts[4]),
                    ContentLength = long.Parse(parts[5])
                };
            }

            public string Write() => ChangesetId + "\t" + Encode(ServerItem) + "\t" + DeletionId + "\t" + (int)ItemType + "\t" + ItemId + "\t" + ContentLength;
        }

        private class CachedChangeset : IChangeset
        {
            private readonly CachedChangesetData _data;

            public CachedChangeset(CachedChangesetData data, IVersionControlServer versionControlServer)
            {
                _data = data;
                VersionControlServer = versionControlServer;
            }

            public IChange[] Changes => _data.Changes.Select(change => new CachedChange(change, VersionControlServer)).ToArray();
            public string Committer => _data.Committer;
            public DateTime CreationDate => _data.CreationDate;
            public string Comment => _data.Comment;
            public int ChangesetId => _data.ChangesetId;
            public IVersionControlServer VersionControlServer { get; }
            public void Get(ITfsWorkspace workspace, IEnumerable<IChange> changes, Action<Exception> ignorableErrorHandler) => workspace.Get(ChangesetId, changes);
        }

        private class CachedChange : IChange
        {
            private readonly CachedChangeData _data;
            private readonly IVersionControlServer _versionControlServer;

            public CachedChange(CachedChangeData data, IVersionControlServer versionControlServer)
            {
                _data = data;
                _versionControlServer = versionControlServer;
            }

            public TfsChangeType ChangeType => _data.ChangeType;
            public IItem Item => new CachedItem(_data.Item, _versionControlServer);
        }

        private class CachedItem : IItem
        {
            private readonly CachedItemData _data;

            public CachedItem(CachedItemData data, IVersionControlServer versionControlServer)
            {
                _data = data;
                VersionControlServer = versionControlServer;
            }

            public IVersionControlServer VersionControlServer { get; }
            public int ChangesetId => _data.ChangesetId;
            public string ServerItem => _data.ServerItem;
            public int DeletionId => _data.DeletionId;
            public TfsItemType ItemType => _data.ItemType;
            public int ItemId => _data.ItemId;
            public long ContentLength => _data.ContentLength;
            public TemporaryFile DownloadFile() => VersionControlServer.GetItem(ServerItem, ChangesetId).DownloadFile();
        }
    }
}
