using System.Diagnostics;
using GitTfs.Core.TfsInterop;

namespace GitTfs.Core
{
    public class CachingVersionControlServer : IVersionControlServer
    {
        private readonly IVersionControlServer _inner;
        private readonly PersistentTfsMetadataCache _cache;
        private readonly IGitTfsRemote _remote;

        public CachingVersionControlServer(IVersionControlServer inner, PersistentTfsMetadataCache cache, IGitTfsRemote remote)
        {
            _inner = inner;
            _cache = cache;
            _remote = remote;
        }

        public IItem GetItem(int itemId, int changesetNumber)
        {
            string cachedPath;
            if (_cache.TryGetRenamePath(itemId, changesetNumber, out cachedPath))
                return _cache.CreateCachedItem(itemId, changesetNumber, cachedPath, this);

            var item = _inner.GetItem(itemId, changesetNumber);
            if (item != null)
                _cache.StoreRenamePath(itemId, changesetNumber, item.ServerItem);
            return item;
        }

        public IItem GetItem(string itemPath, int changesetNumber) => _inner.GetItem(itemPath, changesetNumber);

        public IItem[] GetItems(string itemPath, int changesetNumber, TfsRecursionType recursionType) => _inner.GetItems(itemPath, changesetNumber, recursionType);

        public IEnumerable<IChangeset> QueryHistory(string path, int version, int deletionId, TfsRecursionType recursion, string user, int versionFrom, int versionTo, int maxCount, bool includeChanges, bool slotMode, bool includeDownloadInfo)
        {
            var key = string.Join("\t", path, version, deletionId, recursion, user, versionFrom, versionTo, maxCount, includeChanges, slotMode, includeDownloadInfo);
            int[] cachedIds;
            if (_cache.TryGetHistory(key, out cachedIds))
            {
                var cached = new List<IChangeset>();
                foreach (var id in cachedIds)
                {
                    PersistentTfsMetadataCache.CachedChangesetData cachedChangeset;
                    if (!_cache.TryGetChangeset(id, _remote, this, out cachedChangeset))
                    {
                        cached.Clear();
                        break;
                    }
                    cached.Add(cachedChangeset.ToChangeset());
                }
                if (cached.Count == cachedIds.Length)
                    return cached;
            }

            var history = _inner.QueryHistory(path, version, deletionId, recursion, user, versionFrom, versionTo, maxCount, includeChanges, slotMode, includeDownloadInfo).ToList();
            foreach (var changeset in history)
            {
                try
                {
                    _cache.StoreChangeset(changeset);
                }
                catch (Exception ex)
                {
                    Trace.TraceWarning("warning: failed to cache TFS query history changeset: " + ex.Message);
                }
            }
            _cache.StoreHistory(key, history.Select(changeset => changeset.ChangesetId));
            return history;
        }
    }
}
