namespace Efir.Client;

// Windows SPT strips DownloadHandlerAudioClip.Create_Injected. The radio owns
// one independent Media Foundation player for the lifetime of the window.
internal sealed class ConnectionSound : IDisposable
{
    private static readonly string FileName=Path.Combine(BepInEx.Paths.ConfigPath,"Efir-volume-v2.txt");
    private static int volume=RadioSettings.Read(FileName,40,70);
    private static bool Valid(int n)=>n is >=-100 and <=100 && n!=0;
    internal int Volume=>volume;
    private RadioAudio? player;
    private bool dirty;

    internal void Begin()
    {
        if(volume<0||!OperatingSystem.IsWindows()||player!=null)return;
        try{
            var path=Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location)!,"connection.mp3");
            player=new RadioAudio();
            player.Open(path,volume/100f);
            Plugin.Logger.LogInfo("Efir: playing original connection MP3 (MFPlay)");
        }catch(Exception e){Plugin.Logger.LogWarning("Efir connection audio: "+e.Message);Close();}
    }

    internal void Set(int n)
    {
        if(!Valid(n))return;
        volume=n;dirty=true;
        if(!OperatingSystem.IsWindows()||player==null)return;
        if(n<0){Close();return;}
        try{player.Set(n/100f);}
        catch(Exception e){Plugin.Logger.LogWarning(e.Message);Close();}
    }

    private void Close()
    {
        if(!OperatingSystem.IsWindows()||player==null)return;
        try{player.Dispose();}
        catch(Exception e){Plugin.Logger.LogWarning(e.Message);}
        finally{player=null;}
    }
    public void Dispose()
    {
        Close();
        try{if(dirty)File.WriteAllText(FileName,volume.ToString());}
        catch(Exception e){Plugin.Logger.LogWarning(e.Message);}
    }
}
