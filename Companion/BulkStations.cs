using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Companion;

public partial class Shell
{
    void BulkStations(Window owner){
        var panel=new StackPanel{Margin=new Thickness(22)};
        var dialog=Dialog("Lab • Multiple computers",panel);
        dialog.Owner=owner;dialog.Width=740;dialog.Height=Math.Min(780,SystemParameters.WorkArea.Height);
        var picker=new StackPanel();
        panel.Children.Add(picker);
        picker.Children.Add(Line(store.IsPractice?"Practice • No computer will be contacted":"Choose the exact computers and action",true));
        picker.Children.Add(Line("The current computer and LAB-03 are excluded. Stop timer can cancel an existing Windows shutdown. Restart timers may cause unsaved work to be lost."));
        var boxes=new List<CheckBox>();
        var grid=new UniformGrid{Columns=4};
        for(int i=1;i<=20;i++){
            var name=$"LAB-{i:00}";
            if(!StationActions.Allowed(name))continue;
            var check=new CheckBox{Content=name,Foreground=Foreground,Margin=new Thickness(6)};
            grid.Children.Add(check);boxes.Add(check);
        }
        picker.Children.Add(grid);
        var options=new WrapPanel();
        picker.Children.Add(options);
        options.Children.Add(ActionButton("Select eligible",()=>boxes.ForEach(x=>x.IsChecked=true)));
        options.Children.Add(ActionButton("Clear",()=>boxes.ForEach(x=>x.IsChecked=false)));
        var actions=new (int Code,string Label)[]{(3,"Check audio status"),(1,"Sound on"),(2,"Sound off"),
            (4,"Check filter"),(5,"Start Job Club filter"),(6,"Restore standard filter"),
            (300,"Restart in 5 minutes"),(3600,"Restart in one hour"),(0,"Stop pending timer")};
        actions=actions.Where(x=>!ControlSettings.Disabled(store.IsPractice).Contains(x.Code)).ToArray();
        var choices=new ComboBox{ItemsSource=actions.Select(x=>x.Label).ToArray(),SelectedIndex=0,Padding=new Thickness(7),Margin=new Thickness(4)};
        picker.Children.Add(choices);
        var note=Line("");
        var log=new ListBox{Height=200,Background=Background,Foreground=Foreground};
        var row=new WrapPanel();panel.Children.Add(row);panel.Children.Add(note);panel.Children.Add(log);
        bool running=false,stop=false;
        var cancel=ActionButton("Stop remaining",()=>stop=true);cancel.IsEnabled=false;
        var execute=ActionButton("Review selection",()=>{});
        row.Children.Add(execute);row.Children.Add(cancel);
        dialog.Closing+=(_,e)=>{if(running){stop=true;e.Cancel=true;note.Text="Finishing the current station only…";}};
        execute.Click+=async (_,_)=>{
            if(running || choices.SelectedIndex<0)return;
            var selected=boxes.Where(x=>x.IsChecked==true).Select(x=>x.Content.ToString()).ToArray();
            if(selected.Length==0){note.Text="Choose at least one computer.";return;}
            var command=actions[choices.SelectedIndex];
            string message=command.Label+" • "+selected.Length+" computers\n\n"+string.Join(", ",selected);
            if(!store.IsPractice && MessageBox.Show(dialog,message,"Confirm lab operation",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            running=true;stop=false;picker.IsEnabled=execute.IsEnabled=false;cancel.IsEnabled=true;log.Items.Clear();
            try{
                foreach(string pc in selected){
                    if(stop)break;
                    note.Text=command.Label+" • "+pc;
                    var result=await Task.Run(()=>StationActions.Execute(pc,command.Code,store.IsPractice));
                    log.Items.Add(store.IsPractice?pc+" • "+result:result);
                    log.ScrollIntoView(log.Items[log.Items.Count-1]);
                }
                note.Text="Processed "+log.Items.Count+" of "+selected.Length+". Check the individual results.";
            }finally{
                running=false;picker.IsEnabled=execute.IsEnabled=true;cancel.IsEnabled=false;
                boxes.ForEach(x=>x.IsChecked=false);
            }
        };
        dialog.ShowDialog();
    }
}