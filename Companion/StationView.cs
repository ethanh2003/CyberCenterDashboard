using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace Companion;

internal sealed class StationView : HwndHost
{
    const string Hash="REPLACE_WITH_VERIFIED_SHA256";
    delegate bool WindowCallback(IntPtr window,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumWindows(WindowCallback callback,IntPtr data);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h,out int pid);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr h,StringBuilder name,int n);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr CreateWindowEx(int ex,string cls,string caption,int style,int x,int y,int w,int h,IntPtr owner,IntPtr menu,IntPtr app,IntPtr arg);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr h,IntPtr parent);
    [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr h,bool enabled);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h,int key);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h,int key,int value);
    [DllImport("user32.dll",EntryPoint="SetWindowLongPtrW")] static extern IntPtr SetOwner(IntPtr h,int key,IntPtr owner);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h,int command);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,int flags);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Bounds rect);
    [StructLayout(LayoutKind.Sequential)] struct Bounds{public int Left,Top,Right,Bottom;}
    IntPtr area,viewer;
    Process process;
    readonly DispatcherTimer poll=new(){Interval=TimeSpan.FromMilliseconds(200)};
    readonly Stopwatch elapsed=new();
    internal event Action<string> Info;
    internal bool Connected=>viewer!=IntPtr.Zero && GetParent(viewer)==area && area!=IntPtr.Zero;
    internal StationView(){
        poll.Tick+=(_,_)=>Poll();
        SizeChanged+=(_,_)=>Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(Fit));
    }
    protected override HandleRef BuildWindowCore(HandleRef parent){
        area=CreateWindowEx(0,"static","",0x52000000,0,0,1,1,parent.Handle,IntPtr.Zero,IntPtr.Zero,IntPtr.Zero);
        if(area==IntPtr.Zero)throw new InvalidOperationException();
        return new HandleRef(this,area);
    }
    protected override void DestroyWindowCore(HandleRef handle){Stop();DestroyWindow(handle.Handle);area=IntPtr.Zero;}
    internal void Connect(string station){
        if(!StationActions.Allowed(station)||process!=null||area==IntPtr.Zero)throw new InvalidOperationException();
        LabPolicy.Require();
        string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"TightVNC","tvnviewer.exe");
        using var file=File.OpenRead(path);
        if(Convert.ToHexString(SHA256.HashData(file))!=Hash)throw new InvalidDataException();
        var start=new ProcessStartInfo(path){UseShellExecute=false,WindowStyle=ProcessWindowStyle.Hidden,
            ArgumentList={"-host="+station,"-viewonly=yes","-useclipboard=no","-showcontrols=no","-fullscreen=no"}};
        process=Process.Start(start)??throw new InvalidOperationException();
        elapsed.Restart();poll.Start();
    }
    void Fit(){
        if(Connected && GetClientRect(area,out var r))SetWindowPos(viewer,IntPtr.Zero,0,0,r.Right,r.Bottom,0x74);
    }
    void Poll(){
        try{
            if(process==null || process.HasExited || (viewer!=IntPtr.Zero && !Connected)){
                Stop();Info?.Invoke("Viewer disconnected.");return;
            }
            if(Connected)return;
            if(elapsed.Elapsed.TotalMinutes>2){Stop();Info?.Invoke("Viewer timed out.");return;}
            var owner=new WindowInteropHelper(Window.GetWindow(this)).Handle;
            IntPtr found=IntPtr.Zero;
            EnumWindows((h,_)=>{
                GetWindowThreadProcessId(h,out int pid);
                if(pid!=process.Id)return true;
                var cls=new StringBuilder(128);GetClassName(h,cls,128);
                if(cls.ToString()=="TvnWindowClass")found=h;
                if(cls.ToString()=="#32770"){
                    SetOwner(h,-8,owner);
                    if(!IsWindowVisible(h))ShowWindow(h,1);
                }
                return true;
            },IntPtr.Zero);
            if(found==IntPtr.Zero)return;
            EnableWindow(found,false);
            SetWindowLong(found,-16,(GetWindowLong(found,-16)&~unchecked((int)0xA0CF0000))|0x40000000);
            SetParent(found,area);viewer=found;
            if(!Connected)throw new InvalidOperationException();
            Fit();Info?.Invoke("View only • Remote keyboard and mouse input disabled. Close to disconnect.");
        }catch{Stop();Info?.Invoke("Viewer unavailable. Check station permissions and viewer installation.");}
    }
    internal void Stop(){
        poll.Stop();
        var child=process;process=null;viewer=IntPtr.Zero;
        if(child==null)return;
        try{if(!child.HasExited){child.Kill();child.WaitForExit(1500);}}
        catch(InvalidOperationException){}catch(System.ComponentModel.Win32Exception){Info?.Invoke("Check whether the viewer has disconnected.");}
        finally{child.Dispose();}
    }
}

public partial class Shell
{
    void ViewStation(Window owner,string target){
        if(store.IsPractice){MessageBox.Show(owner,"Practice does not connect to live screens.");return;}
        if(!StationActions.Allowed(target))return;
        if(MessageBox.Show(owner,"Confirm permission to view "+target+" and notify the patron before connecting.",
            "View workstation",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        var host=new StationView();
        var frame=new DockPanel();
        var window=new Window{Owner=owner,Title="Companion • "+target+" • View only",Width=1040,Height=750,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=frame,Background=Background,Foreground=Foreground};
        var note=Line("Connecting to "+target+"…");
        var close=ActionButton("Disconnect",window.Close);
        DockPanel.SetDock(close,Dock.Bottom);frame.Children.Add(close);
        DockPanel.SetDock(note,Dock.Top);frame.Children.Add(note);
        frame.Children.Add(host);
        host.Info+=text=>note.Text=text;
        window.Loaded+=(_,_)=>{
            try{host.Connect(target);}catch{note.Text="Cannot start the approved viewer. Verify the signed installation and permissions.";}
        };
        window.Closing+=(_,_)=>host.Stop();
        window.ShowDialog();
    }
}