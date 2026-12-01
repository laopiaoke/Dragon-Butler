namespace DragonButler.Core.M1;

/// <summary>
/// 拿「一个目录里所有文件加起来多大」当进度读数。
///
/// 为什么是这个：真实下载不会告诉我们百分比，但它在往磁盘里写。文件总字节只增不减，
/// 是最难伪造、也最贴近「它到底有没有在干活」的读数。卡住的下载大小不变，
/// 于是判定机会准确地等到无进展阈值。
///
/// 踩过的坑：目录里文件数在变（新文件不断出现），所以必须每次重新遍历，
/// 不能缓存文件清单——缓存了就只能看到老文件的增长，新分片全被漏掉。
/// </summary>
public static class DirectorySizeProbe
{
    /// <summary>
    /// 返回目录下所有文件的总字节数。目录不存在返回 0——「还没开始下」和「下到 0 字节」
    /// 在这条链上是同一个事实，都不算进展。
    /// </summary>
    public static long Measure(string directory)
    {
        if (string.IsNullOrWhiteSpace(directory)) return 0;
        if (!Directory.Exists(directory)) return 0;

        long total = 0;
        try
        {
            foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
            {
                try
                {
                    total += new FileInfo(file).Length;
                }
                catch (Exception)
                {
                    // 正在写的文件会短暂锁住 / 被删掉，跳过这一只，别让整次测量失败。
                }
            }
        }
        catch (Exception)
        {
            // 顶层遍历失败（权限、目录被删）：返回已经数到的部分。
        }

        return total;
    }

    /// <summary>人类可读的大小，写进留痕用。</summary>
    public static string Describe(long bytes)
    {
        if (bytes <= 0) return "0 字节";
        double gb = bytes / 1024.0 / 1024.0 / 1024.0;
        if (gb >= 1) return $"{gb:F2} GB";
        double mb = bytes / 1024.0 / 1024.0;
        if (mb >= 1) return $"{mb:F1} MB";
        return $"{bytes / 1024.0:F1} KB";
    }
}
