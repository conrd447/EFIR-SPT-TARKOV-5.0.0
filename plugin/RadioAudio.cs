using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Efir.Client;

// MFPlay renders the supplied MP3 locally. No system or game mixer changes.
// COM layout per Windows SDK mfplay.h, including skipped vtable slots.
[SupportedOSPlatform("windows")]
internal sealed class RadioAudio : IDisposable
{
    [ComImport,Guid("A714590A-58AF-430A-85BF-44F5EC838D85"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPlayer
    {
        void Play();
        void Pause();
        void Stop();
        void _VtblGap1_7();
        void GetState(out int state);
        void _VtblGap2_5();
        void GetVolume(out float volume);
        void SetVolume(float volume);
        void _VtblGap3_17();
        void Shutdown();
    }

    [DllImport("mfplay.dll",CharSet=CharSet.Unicode,ExactSpelling=true,PreserveSig=false)]
    private static extern void MFPCreateMediaPlayer(string url,int autoplay,uint flags,IntPtr callback,IntPtr window,
        [MarshalAs(UnmanagedType.Interface)] out IPlayer player);

    private IPlayer? device;
    internal void Open(string path,float level)
    {
        MFPCreateMediaPlayer(path,0,1,IntPtr.Zero,IntPtr.Zero,out var player);
        device=player;
        player.SetVolume(level);
        player.Play();
    }
    internal void Set(float level)=>device!.SetVolume(level);
    internal int State(){device!.GetState(out int state);return state;}
    internal float Level(){device!.GetVolume(out float volume);return volume;}
    public void Dispose()
    {
        if(device is not {} player)return;
        device=null;
        try{player.Shutdown();}
        finally{Marshal.FinalReleaseComObject(player);}
    }
}
