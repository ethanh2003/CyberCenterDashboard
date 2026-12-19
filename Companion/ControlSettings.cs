using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace Companion;

internal static class ControlSettings
{
    internal static readonly Dictionary<int,string> Labels=new(){
        [1]="Sound on",[2]="Sound off",[3]="Audio status",[4]="Filter status",[5]="Start Job Club filter",[6]="Restore standard filter",
        [120]="2 min restart",[300]="5 min restart",[3600]="1 hour restart",[0]="Stop timer",[7]="View PC",[8]="Manage multiple computers"
    };
    static readonly string FileName=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"CyberCenterCompanion","controls.json");
    internal static HashSet<int> Practice=[];
    internal static HashSet<int> Disabled(bool practice){
        if(practice)return new(Practice);
        try{return JsonSerializer.Deserialize<HashSet<int>>(File.ReadAllText(FileName))??Labels.Keys.ToHashSet();}
        catch(FileNotFoundException){return [];}
        catch(DirectoryNotFoundException){return [];}
        catch{return Labels.Keys.ToHashSet();}
    }
    internal static void Save(HashSet<int> disabled,HashSet<int> before,bool practice){
        if(!practice)LabPolicy.Require(true);
        if(!Disabled(practice).SetEquals(before))throw new InvalidOperationException();
        if(practice){Practice=new(disabled);return;}
        Directory.CreateDirectory(Path.GetDirectoryName(FileName));
        var temp=FileName+"."+Guid.NewGuid().ToString("N");
        try{
            File.WriteAllText(temp,JsonSerializer.Serialize(disabled));
            File.Move(temp,FileName,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}

public partial class Shell
{
    void ConfigureControls(Window owner){
        var body=new StackPanel{Margin=new Thickness(18)};
        var dialog=Dialog("Available workstation controls",body);dialog.Owner=owner;
        dialog.Height=Math.Min(720,SystemParameters.WorkArea.Height);
        body.Children.Add(Line(store.IsPractice?"Practice only":"Applies to Companion on this workstation. Windows permissions still apply."));
        var previous=ControlSettings.Disabled(store.IsPractice);
        var boxes=new Dictionary<int,CheckBox>();
        foreach(var item in ControlSettings.Labels){
            var check=new CheckBox{Content=item.Value,IsChecked=!previous.Contains(item.Key),Margin=new Thickness(6),Foreground=Foreground};
            body.Children.Add(check);boxes.Add(item.Key,check);
        }
        var result=Line("");body.Children.Add(result);
        body.Children.Add(ActionButton("Save controls",()=>{
            try{
                ControlSettings.Save(boxes.Where(b=>b.Value.IsChecked!=true).Select(b=>b.Key).ToHashSet(),previous,store.IsPractice);
                dialog.Close();
            }catch{result.Text="Save failed. Check role, file permissions and concurrent changes.";}
        }));
        body.Children.Add(ActionButton("Cancel",dialog.Close));dialog.ShowDialog();
    }
}