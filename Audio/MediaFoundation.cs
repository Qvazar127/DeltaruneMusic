using System.Runtime.InteropServices;

namespace DeltaruneMusic;

[ComVisible(true)]
[Guid("766C8FFB-5FDB-4FEA-A28D-B912996F51BD")]
[InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
public interface IMfPlayCallback
{
    [PreserveSig]
    void OnMediaPlayerEvent(IntPtr data);
}

internal static unsafe class MediaFoundation
{
    // These slots follow the IMFPMediaPlayer ABI in the Windows SDK's mfplay.h.
    private const int PlaySlot = 3;
    private const int PauseSlot = 4;
    private const int StopSlot = 5;
    private const int SetPositionSlot = 7;
    private const int VolumeSlot = 20;
    private const int ShutdownSlot = 38;

    [DllImport("mfplay.dll", EntryPoint = "MFPCreateMediaPlayer", CharSet = CharSet.Unicode)]
    public static extern int Open(string path, [MarshalAs(UnmanagedType.Bool)] bool autoPlay, uint options,
        IntPtr callback, IntPtr videoWindow, out IntPtr player);

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct Position
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public long Ticks;
    }

    private static IntPtr Method(IntPtr player, int slot) => (*(IntPtr**)player)[slot];

    private static int Call(IntPtr player, int slot) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, int>)Method(player, slot))(player);

    public static int Play(IntPtr player) => Call(player, PlaySlot);
    public static int Pause(IntPtr player) => Call(player, PauseSlot);
    public static int Stop(IntPtr player) => Call(player, StopSlot);
    public static int Shutdown(IntPtr player) => Call(player, ShutdownSlot);

    public static int SetVolume(IntPtr player, float volume) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, float, int>)Method(player, VolumeSlot))(player, volume);

    public static double Seconds(IntPtr player)
    {
        Guid unit = Guid.Empty;
        var value = new Position();
        const int getPositionSlot = 8;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Position*, int>)Method(player, getPositionSlot))(
            player, &unit, &value);
        return hr >= 0 && value.Type == 20 ? TimeSpan.FromTicks(value.Ticks).TotalSeconds : 0;
    }

    public static int Rewind(IntPtr player, long ticks = 0)
    {
        Guid unit = Guid.Empty;
        var start = new Position { Type = 20, Ticks = ticks }; // VT_I8 in 100 ns units.
        return ((delegate* unmanaged[Stdcall]<IntPtr, Guid*, Position*, int>)Method(player, SetPositionSlot))(
            player, &unit, &start);
    }
}
