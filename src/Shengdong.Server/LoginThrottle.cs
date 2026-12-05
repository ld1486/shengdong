namespace Shengdong.Server;

/// <summary>
/// 节流维度：手机号与来源 IP 分开计，两个维度各自独立锁定。
/// </summary>
internal enum ThrottleScope
{
    /// <summary>按登录手机号节流，挡「盯着一个账号爆破密码」。</summary>
    Phone,

    /// <summary>按来源 IP 节流，挡「同一台机器换着手机号刷榜」。</summary>
    Ip,

    /// <summary>
    /// 按来源 IP 节流班级邀请码尝试。班级码是 6 位、32 个字符（约 10.7 亿种），
    /// 单个 IP 连续猜错这么多轮没有意义，挡掉可以避免「逐码试班」把别人的班摸出来。
    /// </summary>
    Join
}

/// <summary>
/// 登录失败节流：同一手机号在 10 分钟内失败 5 次后锁定 5 分钟；
/// 同一来源 IP 在 10 分钟内失败 30 次后锁定 5 分钟；
/// 同一来源 IP 在 10 分钟内猜错班级邀请码 20 次后锁定 5 分钟。
/// 内存实现，适合当前单实例部署；服务重启后自动清空。
/// IP 阈值刻意比手机号宽松得多：校园网整班学生共用 NAT 出口，
/// 阈值定太低会让一个班同时登录时互相误伤。
/// </summary>
internal sealed class LoginThrottle
{
    private const int MaxPhoneFailures = 5;
    private const int MaxIpFailures = 30;

    // 班级邀请码：一个班几十个学生同一间机房、同一个出口 IP 轮流输码，
    // 正常操作里错几次很常见（记错班、敲错位），所以给到 20 次才锁，
    // 既能挡住脚本逐码试，又不会让一个班排队输码时互相锁死。
    private const int MaxJoinFailures = 20;

    // 三类键加起来大约是原来键数的三倍，阈值同步放大，避免频繁整表遍历。
    private const int PruneThreshold = 1536;

    private const string PhonePrefix = "phone:";
    private const string IpPrefix = "ip:";
    private const string JoinPrefix = "join:";

    private static readonly TimeSpan FailureWindow = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(5);

    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly object _sync = new();

    public bool IsLocked(ThrottleScope scope, string key, out int retryAfterSeconds)
    {
        var compositeKey = BuildKey(scope, key);

        lock (_sync)
        {
            PruneIfNeeded();
            if (_entries.TryGetValue(compositeKey, out var entry) && entry.LockedUntilUtc > DateTime.UtcNow)
            {
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((entry.LockedUntilUtc - DateTime.UtcNow).TotalSeconds));
                return true;
            }

            retryAfterSeconds = 0;
            return false;
        }
    }

    public void RecordFailure(ThrottleScope scope, string key)
    {
        var compositeKey = BuildKey(scope, key);
        var maxFailures = scope switch
        {
            ThrottleScope.Ip => MaxIpFailures,
            ThrottleScope.Join => MaxJoinFailures,
            _ => MaxPhoneFailures
        };

        lock (_sync)
        {
            var now = DateTime.UtcNow;
            if (!_entries.TryGetValue(compositeKey, out var entry) || now - entry.FirstFailureUtc > FailureWindow)
            {
                entry = new Entry { FirstFailureUtc = now };
                _entries[compositeKey] = entry;
            }

            entry.Failures++;
            if (entry.Failures >= maxFailures)
            {
                entry.LockedUntilUtc = now.Add(LockDuration);
            }
        }
    }

    /// <summary>
    /// 登录成功后清掉该维度的失败计数。调用方只在手机号维度上 Reset，
    /// 不要因为一次成功登录就把整个 IP 的失败历史清零，否则共用出口的攻击者
    /// 只要夹一次正确密码就能重置 IP 累计。
    /// </summary>
    public void Reset(ThrottleScope scope, string key)
    {
        lock (_sync)
        {
            _entries.Remove(BuildKey(scope, key));
        }
    }

    private static string BuildKey(ThrottleScope scope, string key)
    {
        // 加前缀区分维度，避免某个手机号恰好等于某个 IP 字符串时互相串味。
        var prefix = scope switch
        {
            ThrottleScope.Ip => IpPrefix,
            ThrottleScope.Join => JoinPrefix,
            _ => PhonePrefix
        };
        return prefix + key;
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
