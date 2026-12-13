using System.IO;
using System.Windows.Media;

namespace AiChatClient.Services.Tts;

/// <summary>
/// 放音：给「HTTP」和「命令行」两个引擎共用——它们都只是产出一个音频档，然后播出来。
///
/// MediaPlayer 是 WPF 物件，必须回到建立它的执行绪才能用，
/// 而合成 / 等命令列都是 async，所以这里统一做一次切执行绪。
/// </summary>
public sealed class TtsAudioPlayer : IDisposable
{
    private readonly MediaPlayer _player = new();
    private readonly object _gate = new();
    private string? _current;

    public TtsAudioPlayer()
    {
        _player.MediaEnded += (_, _) => Cleanup();
        _player.MediaFailed += (_, _) => Cleanup();
    }

    /// <summary>
    /// 播一个音频档。ext 用来给它一个可辨识的副档名（mp3 / wav）。
    /// 会先停掉上一条并清掉它的临时档。
    /// </summary>
    public async Task<bool> PlayAsync(byte[] audio, string ext)
    {
        if (audio.Length == 0)
        {
            return false;
        }

        var path = Path.Combine(Path.GetTempPath(), $"xiaxiang-tts-{Guid.NewGuid():N}.{ext}");

        try
        {
            await File.WriteAllBytesAsync(path, audio);

            Stop();

            lock (_gate)
            {
                CleanupCore();
                _current = path;
            }

            var uri = new Uri(path);

            if (_player.Dispatcher.CheckAccess())
            {
                _player.Open(uri);
                _player.Play();
            }
            else
            {
                await _player.Dispatcher.InvokeAsync(() =>
                {
                    _player.Open(uri);
                    _player.Play();
                });
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 看檔頭猜副檔名：RIFF 是 wav，ID3 或 0xFF 開頭是 mp3。
    /// 命令行工具（例如 edge-tts）預設吐 mp3，不能一律當 wav 處理。
    /// </summary>
    public static string GuessExtension(byte[] audio)
    {
        if (audio.Length >= 4 && audio[0] == 'R' && audio[1] == 'I' && audio[2] == 'F' && audio[3] == 'F')
        {
            return "wav";
        }

        if (audio.Length >= 3 && audio[0] == 'I' && audio[1] == 'D' && audio[2] == '3')
        {
            return "mp3";
        }

        if (audio.Length >= 2 && audio[0] == 0xFF && (audio[1] & 0xE0) == 0xE0)
        {
            return "mp3";
        }

        return "wav";
    }
    public void Stop()
    {
        try
        {
            void Do()
            {
                _player.Stop();
                _player.Close();
            }

            if (_player.Dispatcher.CheckAccess())
            {
                Do();
            }
            else
            {
                _player.Dispatcher.Invoke(Do);
            }
        }
        catch
        {
            // 停不下来也不影响别的
        }
    }

    private void Cleanup()
    {
        lock (_gate)
        {
            CleanupCore();
        }
    }

    private void CleanupCore()
    {
        var path = _current;
        _current = null;

        if (path is null)
        {
            return;
        }

        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 系统会清临时目录
        }
    }

    public void Dispose()
    {
        Stop();

        lock (_gate)
        {
            CleanupCore();
        }

        try
        {
            _player.Close();
        }
        catch
        {
            // 退出时出问题不打扰用户
        }
    }
}
