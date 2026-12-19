using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Companion;

internal static class StationActions
{
    internal static bool Allowed(string name)=>name!=null && !string.Equals(name,Environment.MachineName,StringComparison.OrdinalIgnoreCase)
        && name!="LAB-03" && Enumerable.Range(1,20).Any(i=>name==$"LAB-{i:00}");

    [DllImport("advapi32.dll",EntryPoint="InitiateSystemShutdownExW",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool Schedule(string target,string message,int seconds,bool force,bool restart,uint reason);
    [DllImport("advapi32.dll",EntryPoint="AbortSystemShutdownW",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool Cancel(string target);

    internal static string RestartWarning(int seconds, DateTime now)
    {
        string duration = seconds switch {
            120 => "2 minutes", 300 => "5 minutes", 3600 => "1 hour",
            _ => throw new ArgumentOutOfRangeException(nameof(seconds))
        };
        return $"You will be signed out in {duration} (at {now.AddSeconds(seconds):h:mm:ss tt}) when this computer restarts. Please save all your work now and sign out.";
    }

    internal static string Execute(string name,int action,bool simulation)
    {
        if(!ControlSettings.Labels.ContainsKey(action) || action is 7 or 8 || ControlSettings.Disabled(simulation).Contains(action))return "Unavailable action.";
        if(simulation)return "Practice only. No computer was contacted.";
        if(!Allowed(name))return "Select an eligible lab computer. This PC and LAB-03 are excluded.";
        try{
            if(action is 4 or 5 or 6)return name+" • "+FilterProfile.Run(name,action);
            LabPolicy.Require();
            string target=@"\\"+name;
            if(action is 120 or 300 or 3600){
                if(!Schedule(target,RestartWarning(action, DateTime.Now),action,false,true,0x80000000))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                return name+" accepted the restart countdown.";
            }
            if(action==0){
                if(!Cancel(target))throw new Win32Exception(Marshal.GetLastWin32Error());
                return name+" cancelled the pending shutdown.";
            }
            using var service=new ServiceController("Audiosrv",name);
            if(action==1 && service.Status==ServiceControllerStatus.Stopped)service.Start();
            else if(action==2 && service.Status==ServiceControllerStatus.Running)service.Stop(false);
            if(action is 1 or 2)service.WaitForStatus(action==1?ServiceControllerStatus.Running:ServiceControllerStatus.Stopped,TimeSpan.FromSeconds(10));
            return name+"   •   Windows Audio   "+service.Status;
        }catch(Exception e){
            var err=e.GetBaseException() as Win32Exception;
            return name+"   •   Result unconfirmed. Check the workstation and permissions before retrying. "+(err==null?"":"Windows error "+err.NativeErrorCode);
        }
    }
}

public partial class Shell
{
    void AddStationActions(Window dlg,StackPanel panel,StackPanel selectedArea,WrapPanel actions,Func<string> selected)
    {

        var disabled=ControlSettings.Disabled(store.IsPractice);
        var commands=new WrapPanel();
        var note=Line("");note.Visibility=Visibility.Collapsed;
        selectedArea.Children.Add(note);
        WrapPanel Group(string header){
            var buttons=new WrapPanel();
            selectedArea.Children.Add(new Expander{Header=header,Content=buttons,Foreground=Foreground,Margin=new Thickness(4,10,4,3),FontWeight=FontWeights.SemiBold});
            return buttons;
        }
        bool running=false;
        dlg.Closing+=(_,e)=>e.Cancel=running;
        void Add(string label,int action){
            if(disabled.Contains(action))return;
            commands.Children.Add(ActionButton(label,async ()=>{
                note.Visibility=Visibility.Visible;
                var name=selected();
                if(name==null || (!store.IsPractice&&!StationActions.Allowed(name))){note.Text="Choose an eligible workstation. LAB-03 and this PC are excluded.";return;}
                if(running)return;
                string message=action>=120?"Restart "+name+" in "+action/60+" minutes? Unsaved work may be lost.":
                    action==0?"Cancel the pending Windows shutdown on "+name+"?":label+" on "+name+"?";
                if(!store.IsPractice && action!=3 && action!=4 && MessageBox.Show(dlg,message,"Confirm workstation action",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
                running=true;panel.IsEnabled=false;note.Text="Contacting "+name+"…";
                try{note.Text=await Task.Run(()=>StationActions.Execute(name,action,store.IsPractice));}
                finally{running=false;panel.IsEnabled=true;}
            }));
        }
        if(!disabled.Contains(7))actions.Children.Add(ActionButton("View PC",()=>ViewStation(dlg,selected())));
        if(new[]{4,5,6}.Any(id=>!disabled.Contains(id)))commands=Group("Internet filter");
        Add("Filter status",4);Add("Start Job Club filter",5);Add("Restore standard filter",6);
        if(new[]{1,2,3}.Any(id=>!disabled.Contains(id)))commands=Group("Sound");
        Add("Audio status",3);Add("Sound on",1);Add("Sound off",2);
        if(new[]{120,300,3600,0}.Any(id=>!disabled.Contains(id)))commands=Group("Restart timers");
        Add("2 min restart",120);Add("5 min restart",300);Add("1 hour restart",3600);Add("Stop timer",0);
    }
}