using System.Diagnostics;
using System.IO;
using System.Text;

namespace AiChatClient.Services.Tts;

/// <summary>
/// 走命令行的语音：用户填一条命令范本，程序只负责「把文字交出去、把 wav 播出来」。
///
/// 这样谁想用 Piper、GPT-SoVITS、自己写的脚本都行——**程序本身不分发任何模型**，
/// 也就不背别人的协议。
///
/// 范本里两个占位符：
///   {text} 会被换成一段文字档的路径（UTF-8）
///   {out}  期望命令把音档写到这个路径
/// </summary>
public sealed class CliTtsEngine : ITtsEngine
{
    private readonly TtsAudioPlayer _player;
    private readonly string _template;

    public CliTtsEngine(TtsAudioPlayer player, string template)
    {
        _player = player;
        _template = template ?? "";
    }

    public string Id => "cli";

    public bool IsAvailable =>
        !string.IsNullOrWhiteSpace(_template)
        && _template.Contains("{out}", StringComparison.Ordinal);

    public IReadOnlyList<string> Voices() => Array.Empty<string>();

    public async Task<bool> SpeakAsync(TtsRequest request, CancellationToken cancellationToken)
    {
        if (!IsAvailable || string.IsNullOrWhiteSpace(request.Text))
        {
            return false;
        }

        var id = Guid.NewGuid().ToString("N");
        var textFile = Path.Combine(Path.GetTempPath(), $"xiaxiang-cli-{id}.txt");
        var outFile = Path.Combine(Path.GetTempPath(), $"xiaxiang-cli-{id}.wav");

        try
        {
            await File.WriteAllTextAsync(textFile, request.Text, new UTF8Encoding(false), cancellationToken);

            var command = _template
                .Replace("{text}", textFile, StringComparison.OrdinalIgnoreCase)
                .Replace("{out}", outFile, StringComparison.OrdinalIgnoreCase);

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c " + command,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var process = Process.Start(psi);
            if (process is null)
            {
                return false;
            }

            var finished = await Task.Run(() => process.WaitForExit(120000), cancellationToken);
            if (!finished)
            {
                try
                {
                    process.Kill(true);
                }
                catch
                {
                    // 杀不掉也只能算了
                }

                return false;
            }

            if (!File.Exists(outFile))
            {
                return false;
            }

            var bytes = await File.ReadAllBytesAsync(outFile, cancellationToken);
            return await _player.PlayAsync(bytes, "wav");
        }
        catch
        {
            return false;
        }
        finally
        {
            foreach (var path in new[] { textFile, outFile })
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch
                {
                    // 临时档删不掉无妨
                }
            }
        }
    }

    public void Stop() => _player.Stop();
}
