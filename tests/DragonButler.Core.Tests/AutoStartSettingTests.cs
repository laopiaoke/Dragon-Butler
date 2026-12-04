using System;
using System.IO;
using DragonButler.Core;
using Xunit;

namespace DragonButler.Core.Tests;

/// <summary>
/// 开机自启这条设置的落盘与默认值。
///
/// <para>
/// 真正的注册表读写在 App 层（<c>AutoStart</c>），它只在真机上才有意义；
/// 这里守的是「设置说得出口、也存得下来」这一半——默认必须是关的，
/// 关掉程序再打开还得是上次那个值。
/// </para>
/// </summary>
public sealed class AutoStartSettingTests
{
    [Fact]
    public void 默认是关的()
    {
        // 会改变电脑行为的开关不该出厂就替用户打开，这一条和「结束后自动关机」同一个理由。
        Assert.False(new ShellSettings().AutoStartEnabled);
    }

    [Fact]
    public void 勾上之后存下来_重新读还在()
    {
        using var temp = new TempStore();
        ShellSettings settings = temp.Store.Load();
        settings.AutoStartEnabled = true;
        temp.Store.Save(settings);

        Assert.True(temp.Store.Load().AutoStartEnabled);
    }

    [Fact]
    public void 取消之后存下来_重新读是关的()
    {
        using var temp = new TempStore();
        ShellSettings settings = temp.Store.Load();
        settings.AutoStartEnabled = true;
        temp.Store.Save(settings);

        settings = temp.Store.Load();
        settings.AutoStartEnabled = false;
        temp.Store.Save(settings);

        Assert.False(temp.Store.Load().AutoStartEnabled);
    }

    [Fact]
    public void 和别的设置互不干扰()
    {
        using var temp = new TempStore();
        ShellSettings settings = temp.Store.Load();
        settings.AutoStartEnabled = true;
        settings.ShutdownEnabled = true;
        settings.ScheduleEnabled = true;
        settings.ScheduleTime = "03:07";
        temp.Store.Save(settings);

        ShellSettings reloaded = temp.Store.Load();
        Assert.True(reloaded.AutoStartEnabled);
        Assert.True(reloaded.ShutdownEnabled);
        Assert.True(reloaded.ScheduleEnabled);
        Assert.Equal("03:07", reloaded.ScheduleTime);
    }

    [Fact]
    public void 设置文件坏了_回默认值不抛()
    {
        string path = Path.Combine(Path.GetTempPath(), "dragon-autostart-" + Guid.NewGuid().ToString("N")[..8] + ".json");
        File.WriteAllText(path, "{ 这不是 json");
        try
        {
            ShellSettings settings = new ShellSettingsStore(path).Load();
            Assert.False(settings.AutoStartEnabled);
        }
        finally
        {
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    /// <summary>一个指向临时文件的设置仓库，用完删掉。</summary>
    private sealed class TempStore : IDisposable
    {
        private readonly string _path;

        internal TempStore()
        {
            _path = Path.Combine(Path.GetTempPath(), "dragon-autostart-" + Guid.NewGuid().ToString("N")[..8] + ".json");
            Store = new ShellSettingsStore(_path);
        }

        internal ShellSettingsStore Store { get; }

        public void Dispose()
        {
            try
            {
                if (File.Exists(_path)) File.Delete(_path);
            }
            catch (IOException)
            {
                // 临时文件删不掉不影响断言。
            }
        }
    }
}
