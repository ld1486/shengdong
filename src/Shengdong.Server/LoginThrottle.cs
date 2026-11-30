namespace Shengdong.Server;

/// <summary>
/// 登录失败节流：同一手机号在 10 分钟内失败 5 次后锁定 5 分钟。
/// 内存实现，适合当前单实例部署；服务重启后自动清空。
/// </summary>
internal sealed class LoginThrottle
{
    private const int MaxFailures = 5;
    private const int PruneThreshold = 512;

    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly object _sync = new();

    public bool IsLocked(string key, out int retryAfterSeconds)
    {
        lock (_sync)
        {
            PruneIfNeeded();
            if (_entries.TryGetValue(key, out var entry) && entry.LockedUntilUtc > DateTime.UtcNow)
            {
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((entry.LockedUntilUtc - DateTime.UtcNow).TotalSeconds));
                return true;
            }

            retryAfterSeconds = 0;
            return false;
        }
    }

    public void RecordFailure(string key)
    {
        lock (_sync)
        {
            var now = DateTime.UtcNow;
            if (!_entries.TryGetValue(key, out var entry) || now - entry.FirstFailureUtc > FailureWindow)
            {
                entry = new Entry { FirstFailureUtc = now };
                _entries[key] = entry;
            }

            entry.Failures++;
            if (entry.Failures >= MaxFailures)
            {
                entry.LockedUntilUtc = now.Add(LockDuration);
            }
        }
    }

    public void Reset(string key)
    {
        lock (_sync)
        {
            _entries.Remove(key);
        }
    }

    private void PruneIfNeeded()
    {
        if (_entries.Count < PruneThreshold)
        {
            return;
        }

        var now = DateTime.UtcNow;
        foreach (var key in _entries
                     .Where(pair => pair.Value.LockedUntilUtc <= now &&
                                    now - pair.Value.FirstFailureUtc > FailureWindow)
                     .Select(pair => pair.Key)
                     .ToList())
        {
            _entries.Remove(key);
        }
    }

    private sealed class Entry
    {
        public int Failures;
        public DateTime FirstFailureUtc;
        public DateTime LockedUntilUtc;
    }
}
