using System.IO;
using NAudio.Wave;

namespace Shengdong.Client.Audio;

public static class AudioPlayer
{
    public static async Task PlayAsync(string filePath, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException("录音文件不存在。", filePath);
        }

        using var reader = new AudioFileReader(filePath);
        using var output = new WaveOut();
        var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        output.PlaybackStopped += (_, args) =>
        {
            if (args.Exception != null)
            {
                completion.TrySetException(args.Exception);
            }
            else
            {
                completion.TrySetResult(true);
            }
        };

        using var registration = ct.Register(() =>
        {
            try
            {
                output.Stop();
            }
            catch
            {
                // 取消播放时忽略设备错误。
            }

            completion.TrySetCanceled(ct);
        });

        output.Init(reader);
        output.Play();
        await completion.Task;
    }
}
