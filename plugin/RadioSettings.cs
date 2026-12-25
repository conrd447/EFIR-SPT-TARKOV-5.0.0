namespace Efir.Client;

internal static class RadioSettings
{
    // Scale old settings once. The sign stores mute/off with a remembered level.
    internal static int Reduce(int n,int percent)=>Math.Sign(n)*Math.Max(1,(Math.Abs(n)*percent+50)/100);
    internal static int Read(string path,int previous,int percent)
    {
        try{
            bool adjusted=File.Exists(path);
            string source=adjusted?path:path.Replace("-v2.txt",".txt");
            if(File.Exists(source)&&int.TryParse(File.ReadAllText(source),out int n)&&n is >=-100 and <=100 && n!=0)
                return adjusted?n:Reduce(n,percent);
        }catch(IOException){}
        return Reduce(previous,percent);
    }
}
