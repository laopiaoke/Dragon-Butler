using System;
using System.IO;

namespace DragonButler.Core.M1;

/// <summary>
/// 盯一个「只要活着就会往里写」的文件，用它的长度变化判断「活儿还在动」。
///
/// <para>
/// 为什么要多一个探针：BetterGI 自己的日志在任务执行的那几分钟里一行都不写，
/// 只在开头写几行、结束时写一行。只盯它的话，「正在正常跑」和「卡死了」看起来一模一样。
/// 而游戏自己那份 output_log.txt 在整个游玩期间一直在写——它是比 BGI 日志更细的进展证据。
/// </para>
///
/// <para>
/// 只比长度，不读内容：这类日志动辄几百 KB，解析它既没必要也会拖慢每秒一拍的心跳。
/// 长度变小（文件被截断/重建）按「有动静」处理，下一次比较从新长度起算。
/// </para>
/// </summary>
public sealed class GrowingFileProbe
{
    private readonly string _path;
    private long _lastLength;
    private bool _started;

    public GrowingFileProbe(string path) => _path = path ?? "";

    /// <summary>文件当前长度；读不到就是 0。</summary>
    public long Length
    {
        get
        {
            try
            {
                var info = new FileInfo(_path);
                return info.Exists ? info.Length : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }
    }

    /// <summary>
    /// 从现在这个长度起算。开跑前必须先调一次，否则第一次比较会把「上一次运行留下的全部内容」
    /// 当成这一秒的进展，白白推后一次卡住告警。
    /// </summary>
    public void StartAtCurrent()
    {
        _lastLength = Length;
        _started = true;
    }

    /// <summary>自上次以来长度变了就算有进展。</summary>
    public bool Grew()
    {
        long now = Length;

        if (!_started)
        {
            _lastLength = now;
            _started = true;
            return false;
        }

        if (now == _lastLength) return false;

        // 变短（日志轮转/被清空）也算动了，只是要重置基准，免得下一次又「变长」一次。
        _lastLength = now;
        return true;
    }
}
