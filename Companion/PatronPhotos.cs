using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Threading.Tasks;

namespace Companion;

internal static class PatronPhotos
{
    internal const string Finished=@"\\files.example.invalid\CyberCenter\Photos\User Photos";
    internal const string Pending=@"\\files.example.invalid\CyberCenter\Photos\New Photos to Process";
    internal static readonly string[] Extensions=[".bmp",".png",".jpg",".jpeg"];
    internal static string[] Files(string user,string folder){
        if(!PatronAccount.Valid(user) || user.EndsWith('.') || user.Contains(".."))throw new ArgumentException();
        var root=new DirectoryInfo(folder);
        if(!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException();
        return root.GetFiles(user+".*",SearchOption.TopDirectoryOnly)
            .Where(file=>string.Equals(Path.GetFileNameWithoutExtension(file.Name),user,StringComparison.OrdinalIgnoreCase)
                && Extensions.Contains(file.Extension,StringComparer.OrdinalIgnoreCase)
                && !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(file=>file.FullName).ToArray();
    }
    public static BitmapSource Load(string user,bool pending){
        LabPolicy.Require(pending);
        var matches=Files(user,pending?Pending:Finished);
        if(matches.Length!=1)throw new InvalidOperationException(matches.Length==0?"No exact filename match.":"Multiple photo matches. Request an identity review.");
        using var stream=new FileStream(matches.Single(),FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>24*1024*1024)throw new InvalidDataException();
        var source=new BitmapImage();source.BeginInit();source.CacheOption=BitmapCacheOption.OnLoad;
        source.StreamSource=stream;source.DecodePixelWidth=1000;source.EndInit();source.Freeze();return source;
    }
}

public partial class Shell
{
    async void ShowPhoto(Window owner,PatronAccount account,int client,bool pending){
        if(store.IsPractice || !owner.IsActive)return;
        if(MessageBox.Show(owner,"View "+(pending?"the pending identification image":"the patron photo")+" for "+account.User+" for authorized identity verification?",
            "Private record",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        try{
            var image=await Task.Run(()=>{
                var current=PatronAccount.Lookup(account.User);
                if(current?.Id!=account.Id || !Equals(store.LinkedRegistration(current)?["ClientID"],client))
                    throw new UnauthorizedAccessException();
                return PatronPhotos.Load(account.User,pending);
            });
            if(!owner.IsActive)return;
            var panel=new DockPanel{Margin=new Thickness(14)};
            var dialog=new Window{Title="Identity verification • "+account.User,Owner=owner,Content=panel,
                Background=Background,Foreground=Foreground,Width=650,Height=660,ShowInTaskbar=false,
                WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var info=Line("Private • Closes on focus loss or after 60 seconds");
            var close=ActionButton("Close photo",dialog.Close);
            DockPanel.SetDock(info,Dock.Top);panel.Children.Add(info);
            DockPanel.SetDock(close,Dock.Bottom);panel.Children.Add(close);
            var photo=new Image{Source=image,Stretch=Stretch.Uniform};panel.Children.Add(photo);
            var timeout=new DispatcherTimer{Interval=TimeSpan.FromSeconds(60)};
            timeout.Tick+=(_,_)=>dialog.Close();
            dialog.Deactivated+=(_,_)=>{if(dialog.IsVisible)dialog.Close();};
            dialog.Closed+=(_,_)=>{timeout.Stop();photo.Source=null;};
            timeout.Start();dialog.ShowDialog();
        }catch(InvalidOperationException ex) when(ex.Message.StartsWith("No exact")||ex.Message.StartsWith("Multiple photo")){
            MessageBox.Show(owner,ex.Message);
        }catch{if(owner.IsVisible)MessageBox.Show(owner,"Cannot show this image. Check role, identity match, file format and folder permissions.");}
    }
}