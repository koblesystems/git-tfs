using System.Diagnostics;

namespace GitTfs.Core
{
    public class ChangesetCommitCache
    {
        private const string Version = "1";
        private readonly string _cachePath;
        private readonly object _lock = new object();
        private readonly Dictionary<int, string> _globalCommits = new Dictionary<int, string>();
        private readonly Dictionary<ScopedChangesetKey, string> _scopedCommits = new Dictionary<ScopedChangesetKey, string>();
        private readonly Dictionary<ScopedChangesetKey, string> _negativeLookups = new Dictionary<ScopedChangesetKey, string>();
        private readonly Dictionary<string, string> _scannedScopes = new Dictionary<string, string>();
        private bool _loaded;

        public ChangesetCommitCache(string gitDir)
        {
            var cacheRoot = Path.Combine(gitDir, "git-tfs", "cache");
            _cachePath = Path.Combine(cacheRoot, "changeset-commits.tsv");
        }

        public bool TryGetCommit(int changesetId, string remoteRef, string scopeFingerprint, out string sha)
        {
            lock (_lock)
            {
                Load();
                if (!string.IsNullOrEmpty(remoteRef))
                {
                    if (_scopedCommits.TryGetValue(new ScopedChangesetKey(remoteRef, changesetId), out sha))
                        return true;
                }
                else if (_globalCommits.TryGetValue(changesetId, out sha))
                {
                    return true;
                }

                sha = null;
                return false;
            }
        }

        public bool IsKnownMissing(int changesetId, string remoteRef, string scopeFingerprint)
        {
            lock (_lock)
            {
                Load();
                string scannedFingerprint;
                if (!_scannedScopes.TryGetValue(Scope(remoteRef), out scannedFingerprint) || scannedFingerprint != scopeFingerprint)
                    return false;
                return _negativeLookups.ContainsKey(new ScopedChangesetKey(Scope(remoteRef), changesetId));
            }
        }

        public void StoreCommit(int changesetId, string sha, string remoteRef = null, bool save = true)
        {
            lock (_lock)
            {
                Load();
                if (string.IsNullOrEmpty(remoteRef))
                    _globalCommits[changesetId] = sha;
                else
                    _scopedCommits[new ScopedChangesetKey(remoteRef, changesetId)] = sha;
                _negativeLookups.Remove(new ScopedChangesetKey(Scope(remoteRef), changesetId));
                if (save)
                    Save();
            }
        }

        public void MarkScopeScanned(string remoteRef, string scopeFingerprint)
        {
            lock (_lock)
            {
                Load();
                _scannedScopes[Scope(remoteRef)] = scopeFingerprint;
                Save();
            }
        }

        public void StoreMissing(int changesetId, string remoteRef, string scopeFingerprint)
        {
            lock (_lock)
            {
                Load();
                var scope = Scope(remoteRef);
                _scannedScopes[scope] = scopeFingerprint;
                _negativeLookups[new ScopedChangesetKey(scope, changesetId)] = scopeFingerprint;
                Save();
            }
        }

        private static string Scope(string remoteRef) => remoteRef ?? string.Empty;

        private void Load()
        {
            if (_loaded)
                return;
            _loaded = true;
            if (!File.Exists(_cachePath))
                return;

            try
            {
                foreach (var line in File.ReadLines(_cachePath))
                {
                    var parts = line.Split('\t');
                    if (parts.Length == 0 || parts[0] == "v")
                        continue;
                    if (parts[0] == "g" && parts.Length == 3)
                    {
                        _globalCommits[int.Parse(parts[1])] = parts[2];
                    }
                    else if (parts[0] == "s" && parts.Length == 4)
                    {
                        _scopedCommits[new ScopedChangesetKey(Unescape(parts[1]), int.Parse(parts[2]))] = parts[3];
                    }
                    else if (parts[0] == "m" && parts.Length == 4)
                    {
                        _negativeLookups[new ScopedChangesetKey(Unescape(parts[1]), int.Parse(parts[2]))] = Unescape(parts[3]);
                    }
                    else if (parts[0] == "f" && parts.Length == 3)
                    {
                        _scannedScopes[Unescape(parts[1])] = Unescape(parts[2]);
                    }
                }
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to read git-tfs changeset cache: " + ex.Message);
                _globalCommits.Clear();
                _scopedCommits.Clear();
                _negativeLookups.Clear();
                _scannedScopes.Clear();
            }
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_cachePath));
                var tempPath = _cachePath + ".tmp";
                using (var writer = new StreamWriter(tempPath))
                {
                    writer.WriteLine("v\t" + Version);
                    foreach (var pair in _globalCommits.OrderBy(p => p.Key))
                        writer.WriteLine("g\t" + pair.Key + "\t" + pair.Value);
                    foreach (var pair in _scopedCommits.OrderBy(p => p.Key.Scope).ThenBy(p => p.Key.ChangesetId))
                        writer.WriteLine("s\t" + Escape(pair.Key.Scope) + "\t" + pair.Key.ChangesetId + "\t" + pair.Value);
                    foreach (var pair in _negativeLookups.OrderBy(p => p.Key.Scope).ThenBy(p => p.Key.ChangesetId))
                        writer.WriteLine("m\t" + Escape(pair.Key.Scope) + "\t" + pair.Key.ChangesetId + "\t" + Escape(pair.Value));
                    foreach (var pair in _scannedScopes.OrderBy(p => p.Key))
                        writer.WriteLine("f\t" + Escape(pair.Key) + "\t" + Escape(pair.Value));
                }
                if (File.Exists(_cachePath))
                    File.Delete(_cachePath);
                File.Move(tempPath, _cachePath);
            }
            catch (Exception ex)
            {
                Trace.TraceWarning("warning: failed to write git-tfs changeset cache: " + ex.Message);
            }
        }

        private static string Escape(string value) => (value ?? string.Empty).Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n");

        private static string Unescape(string value)
        {
            var result = new System.Text.StringBuilder();
            for (var i = 0; i < value.Length; i++)
            {
                if (value[i] == '\\' && i + 1 < value.Length)
                {
                    i++;
                    switch (value[i])
                    {
                        case 't':
                            result.Append('\t');
                            break;
                        case 'r':
                            result.Append('\r');
                            break;
                        case 'n':
                            result.Append('\n');
                            break;
                        default:
                            result.Append(value[i]);
                            break;
                    }
                }
                else
                {
                    result.Append(value[i]);
                }
            }
            return result.ToString();
        }

        private struct ScopedChangesetKey
        {
            public ScopedChangesetKey(string scope, int changesetId)
            {
                Scope = scope ?? string.Empty;
                ChangesetId = changesetId;
            }

            public string Scope { get; }
            public int ChangesetId { get; }
        }
    }
}
