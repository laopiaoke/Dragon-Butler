using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DragonButler.Core.M1;

/// <summary>
/// 盯着一个日志文件，只交出「上次读完之后新写进来的内容」。
///
/// <para>
/// 为什么不能用「文件有多大」当进展：真机实测过，BGI 跑一条龙的六分钟里日志一行都不写，
/// 而它在等游戏进界面时 CPU 一直 150%–470%。拿文件大小当心跳，卡住的它照样不动，
/// 可是正常跑完的那一次也一样不动——两种情况的读数一模一样，这个信号就废了。
/// 所以这里只做一件事：把新行捞出来，交给判定机去认那个完成锚点。
/// </para>
///
/// <para>
/// 按<strong>字节偏移</strong>读，不按行号：进程写日志时可能只写了半行，
/// 按行读会把那半行当完整一行交出去，下一次再读到它剩下的部分时已经接不上了。
/// </para>
/// </summary>
public sealed class LogTailProbe
{
    private readonly string _path;
    private long _offset;
    private bool _started;

    public LogTailProbe(string path) => _path = path;

    /// <summary>从头扫一遍，把「现在已经在文件里的内容」当成旧账，不当成新进展。</summary>
    public void StartAtEnd()
    {
        try
        {
            _offset = File.Exists(_path) ? new FileInfo(_path).Length : 0;
        }
        catch (Exception)
        {
            _offset = 0;
        }

        _started = true;
    }

    /// <summary>
    /// 交出上次之后新写的完整行。
    ///
    /// <para>
    /// 末尾如果没有换行，那半行<strong>不交</strong>，偏移也不前进——
    /// 等它写完再说。交半行会让「锚点是否出现」的判断在半个词上做决定。
    /// </para>
    /// </summary>
    public IReadOnlyList<string> DrainCompleteLines()
    {
        var lines = new List<string>();

        if (!_started) StartAtEnd();

        long length;
        try
        {
            if (!File.Exists(_path)) return lines;
            length = new FileInfo(_path).Length;
        }
        catch (Exception)
        {
            return lines;
        }

        // 文件比上次记的偏移还短 = 被重建或者被截断了（按天分文件的日志会这样）。
        // 从头读，别拿一个越界的偏移去 Seek。
        if (length < _offset) _offset = 0;
        if (length == _offset) return lines;

        try
        {
            using var fs = new FileStream(
                _path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            fs.Seek(_offset, SeekOrigin.Begin);

            int want = (int)Math.Min(length - _offset, 4 * 1024 * 1024);
            byte[] buffer = new byte[want];
            int got = fs.Read(buffer, 0, want);
            if (got <= 0) return lines;

            // 只处理到最后一个换行符为止，剩下的留给下一拍。
            int lastBreak = -1;
            for (int i = got - 1; i >= 0; i--)
            {
                if (buffer[i] == (byte)'\n')
                {
                    lastBreak = i;
                    break;
                }
            }

            if (lastBreak < 0) return lines;

            _offset += lastBreak + 1;

            string text = Encoding.UTF8.GetString(buffer, 0, lastBreak + 1);
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length > 0) lines.Add(line);
            }
        }
        catch (Exception)
        {
            // 读不到就当这一拍没有新行。日志是辅助信号，读失败不该让判定机跟着崩。
        }

        return lines;
    }
}
