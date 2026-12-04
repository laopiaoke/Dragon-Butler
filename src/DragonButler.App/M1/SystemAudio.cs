using System;
using System.Runtime.InteropServices;
using DragonButler.Core.M1;

namespace DragonButler.App.M1;

/// <summary>
/// 真的去改系统音量。走的是 Windows 自带的音频接口
/// （<c>IAudioEndpointVolume</c>），也就是音量合成器里那个喇叭图标用的同一个东西。
///
/// <para>
/// 为什么不按程序静音：游戏是多进程的（启动器、本体、反作弊、语音），
/// 按进程静音要一个个挑，漏一个就半夜响；而且进程标识在游戏更新后会变。
/// 整体静音一次就够，也正好对得上「半夜挂机」这个场景。
/// </para>
///
/// <para>
/// 为什么不模拟按键（发送静音键）：那种做法改的是「当前前台程序」收到的键，
/// 游戏全屏时可能收不到；而且没有任何办法知道按下之前是什么状态，恢复就成了猜。
/// </para>
/// </summary>
internal static class SystemAudio
{
    /// <summary>
    /// 自检开关：设了这个环境变量就只记录不改动，真机自检用。
    /// 因为自检脚本要反复读音量，真改会把测试机的声音搅乱。
    /// </summary>
    internal const string DryRunVariable = "DRAGONBUTLER_MUTE_DRYRUN";

    /// <summary>自检模式：只把打算做什么写进这个文件，不碰真实音量。</summary>
    internal const string DryRunLogVariable = "DRAGONBUTLER_MUTE_DRYRUN_LOG";

    private static bool DryRun => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DryRunVariable));

    /// <summary>读当前状态。拿不到就返回「未知」，绝不抛。</summary>
    public static MuteSnapshot Capture()
    {
        try
        {
            IAudioEndpointVolume? volume = OpenVolume();
            if (volume == null) return new MuteSnapshot { Muted = false };

            bool muted = false;
            volume.GetMute(out muted);
            float level = 0f;
            volume.GetMasterVolumeLevelScalar(out level);
            return new MuteSnapshot { Muted = muted, Volume = level };
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            UiDiagnostics.Trace("读系统音量失败：" + ex.Message);
            return new MuteSnapshot { Muted = false };
        }
    }

    /// <summary>静音。返回 null = 成功，否则是给人看的原因。</summary>
    public static string? Mute()
    {
        if (DryRun) return DryRunNote("静音", "");

        try
        {
            IAudioEndpointVolume? volume = OpenVolume();
            if (volume == null) return "这台电脑上找不到可以调节的音量设备。";

            volume.SetMute(true, Guid.Empty);
            return null;
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return "静音没成功：" + ex.Message;
        }
    }

    /// <summary>照开跑前的样子恢复。返回 null = 成功，否则是给人看的原因。</summary>
    public static string? Restore(MuteSnapshot before)
    {
        RestoreAction action = MuteRules.Plan(before);
        if (DryRun) return DryRunNote("恢复", action.ToString());

        try
        {
            IAudioEndpointVolume? volume = OpenVolume();
            if (volume == null) return "这台电脑上找不到可以调节的音量设备，声音可能还是静着的。";

            switch (action)
            {
                case RestoreAction.KeepMuted:
                    // 开跑前用户自己静着音。我们只把静音标志摆回去，音量值从头到尾没动过。
                    volume.SetMute(true, Guid.Empty);
                    return null;

                case RestoreAction.UnmuteOnly:
                    volume.SetMute(false, Guid.Empty);
                    return null;

                case RestoreAction.UnmuteAndRestoreVolume:
                    volume.SetMute(false, Guid.Empty);
                    volume.SetMasterVolumeLevelScalar(before.Volume, Guid.Empty);
                    return null;

                default:
                    return null;
            }
        }
        catch (Exception ex) when (IsExpected(ex))
        {
            return "恢复声音没成功：" + ex.Message;
        }
    }

    /// <summary>
    /// 自检模式下不真改，只把「本来要做什么」记一行到磁盘，好让脚本能核对。
    /// </summary>
    private static string? DryRunNote(string action, string detail)
    {
        string? path = Environment.GetEnvironmentVariable(DryRunLogVariable);
        if (string.IsNullOrWhiteSpace(path))
        {
            UiDiagnostics.Trace("自检模式：跳过" + action);
            return null;
        }

        try
        {
            string line = $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}  {action}{(detail.Length == 0 ? "" : "：" + detail)}{Environment.NewLine}";
            System.IO.File.AppendAllText(path, line);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            UiDiagnostics.Trace("自检记录写不进去：" + ex.Message);
        }

        return null;
    }

    /// <summary>打开默认的输出设备。没有设备时返回 null。</summary>
    private static IAudioEndpointVolume? OpenVolume()
    {
        IMMDeviceEnumerator? enumerator = null;
        IMMDevice? device = null;
        try
        {
            // 用 CLSID 现造，而不是 `new MMDeviceEnumeratorComObject()` 再转型：
            // C# 不允许把一个 ComImport 类直接当接口用（CS0030）。走 Activator
            // 拿到的是真的 COM 对象，转成接口那一步就是 QueryInterface。
            Type? coclass = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (coclass == null) return null;

            object? created = Activator.CreateInstance(coclass);
            if (created == null) return null;

            enumerator = (IMMDeviceEnumerator)created;
            int hr = enumerator.GetDefaultAudioEndpoint(EDataFlow.eRender, ERole.eMultimedia, out device);
            if (hr != 0 || device == null) return null;

            Guid iid = typeof(IAudioEndpointVolume).GUID;
            hr = device.Activate(ref iid, CLSCTX.CLSCTX_INPROC_SERVER, IntPtr.Zero, out IntPtr ptr);
            if (hr != 0 || ptr == IntPtr.Zero) return null;

            return (IAudioEndpointVolume)Marshal.GetObjectForIUnknown(ptr);
        }
        finally
        {
            if (device != null) Marshal.ReleaseComObject(device);
            if (enumerator != null) Marshal.ReleaseComObject(enumerator);
        }
    }

    /// <summary>
    /// 这些异常在这类场景里都属于「现在不行」，不该让程序崩：
    /// COM 没注册、设备被独占、驱动抽风。
    /// </summary>
    private static bool IsExpected(Exception ex)
    {
        return ex is COMException
            or InvalidCastException
            or MissingMemberException
            or NotSupportedException
            or UnauthorizedAccessException
            or System.IO.IOException;
    }

    // ===== COM 声明。名字与顺序必须和 Windows SDK 里的接口一致。 =====

    private enum EDataFlow
    {
        eRender = 0,
        eCapture = 1,
        eAll = 2,
    }

    private enum ERole
    {
        eConsole = 0,
        eMultimedia = 1,
        eCommunications = 2,
    }

    [Flags]
    private enum CLSCTX
    {
        CLSCTX_INPROC_SERVER = 0x1,
        CLSCTX_INPROC_HANDLER = 0x2,
        CLSCTX_LOCAL_SERVER = 0x4,
        CLSCTX_REMOTE_SERVER = 0x10,
    }


    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(EDataFlow dataFlow, int stateMask, out IntPtr devices);

        int GetDefaultAudioEndpoint(EDataFlow dataFlow, ERole role, out IMMDevice endpoint);

        int GetDevice(string id, out IMMDevice device);

        int RegisterEndpointNotificationCallback(IntPtr client);

        int UnregisterEndpointNotificationCallback(IntPtr client);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, CLSCTX clsCtx, IntPtr activationParams, out IntPtr interfacePointer);

        int OpenPropertyStore(int access, out IntPtr properties);

        int GetId(out string id);

        int GetState(out int state);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr notify);

        int UnregisterControlChangeNotify(IntPtr notify);

        int GetChannelCount(out uint channelCount);

        int SetMasterVolumeLevel(float levelDb, Guid eventContext);

        int SetMasterVolumeLevelScalar(float level, Guid eventContext);

        int GetMasterVolumeLevel(out float levelDb);

        int GetMasterVolumeLevelScalar(out float level);

        int SetChannelVolumeLevel(uint channel, float levelDb, Guid eventContext);

        int SetChannelVolumeLevelScalar(uint channel, float level, Guid eventContext);

        int GetChannelVolumeLevel(uint channel, out float levelDb);

        int GetChannelVolumeLevelScalar(uint channel, out float level);

        int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, Guid eventContext);

        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);

        int GetVolumeStepInfo(out uint step, out uint stepCount);

        int VolumeStepUp(Guid eventContext);

        int VolumeStepDown(Guid eventContext);

        int QueryHardwareSupport(out uint hardwareSupportMask);

        int GetVolumeRange(out float minDb, out float maxDb, out float incrementDb);
    }
}
