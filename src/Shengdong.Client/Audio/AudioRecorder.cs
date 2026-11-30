using System.IO;
using System.Diagnostics;
using NAudio.Wave;

namespace Shengdong.Client.Audio;

public sealed class RecordingResult
{
    public string FilePath { get; set; } = "";
    public int DurationMs { get; set; }
    public List<double> Levels { get; set; } = new();
}

public sealed class AudioRecorder : IDisposable
{
    private readonly object _sync = new();
    private readonly List<double> _levels = new();
    private WaveIn? _waveIn;
    private WaveFileWriter? _writer;
    private ManualResetEventSlim? _stopped;
    private Stopwatch _stopwatch = new();
    private string? _filePath;

    public bool IsRecording { get; private set; }

    public double CurrentLevel { get; private set; }

    public static bool HasMicrophone
    {
        get
        {
            try
            {
                return WaveIn.DeviceCount > 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public void Start()
    {
        if (IsRecording)
        {
            return;
        }

        if (WaveIn.DeviceCount == 0)
        {
            throw new InvalidOperationException("未检测到麦克风，请连接麦克风后重试。");
        }

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Shengdong",
            "recordings");
        Directory.CreateDirectory(directory);
        _filePath = Path.Combine(directory, $"answer-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.wav");

        var waveIn = new WaveIn
        {
            WaveFormat = new WaveFormat(16000, 1),
            BufferMilliseconds = 100,
            NumberOfBuffers = 4
        };
        var writer = new WaveFileWriter(_filePath, waveIn.WaveFormat);

        lock (_sync)
        {
            _levels.Clear();
            _waveIn = waveIn;
            _writer = writer;
            _stopped = new ManualResetEventSlim(false);
            _stopwatch = Stopwatch.StartNew();
            CurrentLevel = 0;
            IsRecording = true;
        }

        waveIn.DataAvailable += OnDataAvailable;
        waveIn.RecordingStopped += OnRecordingStopped;
        waveIn.StartRecording();
    }

    public RecordingResult Stop()
    {
        WaveIn? waveIn;
        WaveFileWriter? writer;
        ManualResetEventSlim? stopped;
        int durationMs;
        List<double> levels;

        lock (_sync)
        {
            if (!IsRecording)
            {
                return new RecordingResult
                {
                    FilePath = _filePath ?? "",
                    DurationMs = 0,
                    Levels = new List<double>()
                };
            }

            IsRecording = false;
            _stopwatch.Stop();
            durationMs = (int)_stopwatch.ElapsedMilliseconds;
            waveIn = _waveIn;
            writer = _writer;
            stopped = _stopped;
            _waveIn = null;
            _writer = null;
            _stopped = null;
            levels = SampleLevels(_levels);
        }

        try
        {
            waveIn?.StopRecording();
            stopped?.Wait(3000);
        }
        catch
        {
            // 设备被拔出时仍然返回已经录到的内容。
        }

        lock (_sync)
        {
            try
            {
                writer?.Dispose();
            }
            catch
            {
                // 忽略关闭 WAV 写入器时的设备错误。
            }

            try
            {
                waveIn?.Dispose();
            }
            catch
            {
                // 忽略设备释放错误。
            }
        }

        stopped?.Dispose();
        return new RecordingResult
        {
            FilePath = _filePath ?? "",
            DurationMs = Math.Max(durationMs, 300),
            Levels = levels
        };
    }

    public void Cancel()
    {
        if (IsRecording)
        {
            Stop();
        }

        try
        {
            if (!string.IsNullOrWhiteSpace(_filePath) && File.Exists(_filePath))
            {
                File.Delete(_filePath);
            }
        }
        catch
        {
            // 临时文件清理失败不影响作答。
        }
    }

    private void OnDataAvailable(object? sender, WaveInEventArgs e)
    {
        lock (_sync)
        {
            if (_writer == null)
            {
                return;
            }

            try
            {
                _writer.Write(e.Buffer, 0, e.BytesRecorded);
            }
            catch
            {
                return;
            }

            var peak = 0d;
            for (var i = 0; i + 1 < e.BytesRecorded; i += 2)
            {
                var sample = Math.Abs(BitConverter.ToInt16(e.Buffer, i)) / 32768d;
                if (sample > peak)
                {
                    peak = sample;
                }
            }

            _levels.Add(Math.Round(peak, 3));
            CurrentLevel = peak;
        }
    }

    private void OnRecordingStopped(object? sender, StoppedEventArgs e)
    {
        _stopped?.Set();
    }

    private static List<double> SampleLevels(List<double> levels)
    {
        if (levels.Count <= 120)
        {
            return new List<double>(levels);
        }

        var result = new List<double>(120);
        for (var i = 0; i < 120; i++)
        {
            var index = (int)Math.Round(i * (levels.Count - 1) / 119d);
            result.Add(levels[index]);
        }

        return result;
    }

    public void Dispose()
    {
        if (IsRecording)
        {
            Stop();
        }
    }
}
