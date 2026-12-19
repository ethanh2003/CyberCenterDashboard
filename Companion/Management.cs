using System;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Threading.Tasks;

namespace Companion;

sealed partial class Store
{
    public DataTable StatisticsTable(int index)
    {
        using var c=Open(index==0?Page.Patrons:index==4?Page.Problems:Page.Activity);
        return Query(c,index switch{
            0=>@"SELECT TOP 36 Format(IntakeDate,'yyyy-mm') AS [Month], Count(*) AS Registrations
                FROM ClientMainInfo WHERE IntakeDate Is Not Null GROUP BY Format(IntakeDate,'yyyy-mm') ORDER BY Format(IntakeDate,'yyyy-mm') DESC",
            1=>@"SELECT TOP 90 DateValue(EventTimeStamp) AS [Day], Count(*) AS Logins FROM WorkstationEvents
                WHERE [Event]='User logged on' AND EventTimeStamp Is Not Null GROUP BY DateValue(EventTimeStamp) ORDER BY DateValue(EventTimeStamp) DESC",
            2=>@"SELECT ComputerName, Count(*) AS Logins, Max(EventTimeStamp) AS Latest FROM WorkstationEvents
                WHERE [Event]='User logged on' GROUP BY ComputerName ORDER BY Count(*) DESC",
            3=>@"SELECT Hour(EventTimeStamp) AS [Hour], Count(*) AS Logins FROM WorkstationEvents
                WHERE [Event]='User logged on' AND EventTimeStamp Is Not Null GROUP BY Hour(EventTimeStamp) ORDER BY Hour(EventTimeStamp)",
            4=>@"SELECT Affected_Resource, Count(*) AS Reports, Max(Reported_Date) AS Latest FROM ProblemLog
                GROUP BY Affected_Resource ORDER BY Count(*) DESC",
            5=>@"SELECT TOP 36 Format(EventTimeStamp,'yyyy-mm') AS [Month], Count(*) AS Logins FROM WorkstationEvents
                WHERE [Event]='User logged on' AND EventTimeStamp Is Not Null GROUP BY Format(EventTimeStamp,'yyyy-mm') ORDER BY Format(EventTimeStamp,'yyyy-mm') DESC",
            _=>throw new ArgumentOutOfRangeException()
        });
    }
}

public partial class Shell
{
    TextBlock Line(string text,bool header=false)=>new(){Text=text,TextWrapping=TextWrapping.Wrap,FontSize=header?18:14,
        FontWeight=header?FontWeights.SemiBold:FontWeights.Normal,Margin=new Thickness(5,header?13:4,5,8)};

    async void Lab()
    {
        if(busy)return;
        busy=true;
        DataTable machines;
        try{machines=(await Task.Run(()=>store.Read(Page.Workstations))).Rows;}
        catch{Status.Text="Cannot load workstation events. Check the connection.";return;}
        finally{busy=false;}
        var panel=new StackPanel{Margin=new Thickness(20)};
        var dlg=Dialog("Computer management",panel);
        dlg.Width=Math.Min(1020,SystemParameters.WorkArea.Width);dlg.Height=Math.Min(820,SystemParameters.WorkArea.Height);
        var head=new DockPanel();
        if(!ControlSettings.Disabled(store.IsPractice).Contains(8)){
            var bulk=ActionButton("Select multiple",()=>BulkStations(dlg));
            DockPanel.SetDock(bulk,Dock.Right);head.Children.Add(bulk);
        }
        head.Children.Add(Line("Last recorded activity · Availability unknown"));
        panel.Children.Add(head);
        string selected=Selected?.Table.Columns.Contains("ComputerName")==true?Selected["ComputerName"].ToString():null;
        var options=store.IsPractice?new[]{"DEMO01"}:Enumerable.Range(1,20).Select(i=>$"LAB-{i:00}").ToArray();
        var tiles=new UniformGrid{Columns=store.IsPractice?1:5};
        var summary=Line("",true);
        var actions=new WrapPanel();
        var selectedArea=new StackPanel();
        void SelectPc(string pc){
            selected=pc;
            foreach(Button b in tiles.Children){
                bool active=Equals(b.Tag,pc);
                b.Background=active?ColorOf("#126B68"):(Brush)Resources["Card"];
                b.Foreground=active?Brushes.White:Foreground;
            }
            selectedArea.Visibility=pc==null?Visibility.Collapsed:Visibility.Visible;
            summary.Text=pc==null?"Choose a workstation":pc;
        }
        foreach(var name in options){
            var row=machines.AsEnumerable().FirstOrDefault(r=>string.Equals(name,r[0].ToString(),StringComparison.OrdinalIgnoreCase));
            var tile=ActionButton("",()=>SelectPc(name));
            var cell=new StackPanel();
            cell.Children.Add(new TextBlock{Text=name,FontWeight=FontWeights.SemiBold,HorizontalAlignment=HorizontalAlignment.Center,FontSize=16});
            cell.Children.Add(new TextBlock{Text=row?[1] is DateTime dt?dt.ToString(dt.Date==DateTime.Today?"t":"MMM d · h:mm tt"):"No events",FontSize=12,Margin=new Thickness(0,4,0,0),HorizontalAlignment=HorizontalAlignment.Center});
            tile.Content=cell;Accessible(tile,name);
            tile.Tag=name;tile.BorderBrush=Foreground;tile.Background=Background;
            tiles.Children.Add(tile);
        }
        panel.Children.Add(tiles);panel.Children.Add(summary);panel.Children.Add(selectedArea);selectedArea.Children.Add(actions);
        SelectPc(options.FirstOrDefault(x=>string.Equals(x,selected,StringComparison.OrdinalIgnoreCase)));
        actions.Children.Add(ActionButton("History",()=>{dlg.Close();Load(Page.Activity,selected);}));
        actions.Children.Add(ActionButton("Related problems",()=>{dlg.Close();Load(Page.Problems,selected);}));
        actions.Children.Add(ActionButton("Report problem",()=>{dlg.Close();Editor(null,Page.Problems,selected);}));
        AddStationActions(dlg,panel,selectedArea,actions,()=>selected);
        dlg.ShowDialog();
    }

    void Statistics()
    {
        var panel=new StackPanel{Margin=new Thickness(18)};
        var dlg=Dialog("Statistics",panel);dlg.Width=800;dlg.Height=Math.Min(740,SystemParameters.WorkArea.Height);
        var tabs=new WrapPanel();panel.Children.Add(tabs);
        var info=Line("");panel.Children.Add(info);
        var table=new DataGrid{Height=440,IsReadOnly=true,CanUserAddRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,
            RowBackground=Background,Foreground=Foreground,Background=Background,GridLinesVisibility=DataGridGridLinesVisibility.None};
        panel.Children.Add(table);
        string[] titles=["Registrations","Daily logins","By computer","By hour","Problem reports","Monthly logins"];
        async void ShowReport(int index){
            tabs.IsEnabled=false;info.Text="Loading…";table.ItemsSource=null;
            try{
                var result=await Task.Run(()=>store.StatisticsTable(index));
                table.ItemsSource=result.DefaultView;
                info.Text=titles[index]+"   •   "+(index switch{0=>"Latest 36 recorded months",4=>"All reported problems",1=>"Latest 90 days with login events",5=>"Latest 36 months with login events",_=>"All recorded User logged on events"});
            }catch{info.Text="Report unavailable. Check the Access connection.";}
            finally{tabs.IsEnabled=true;}
        }
        for(int i=0;i<titles.Length;i++){int index=i;tabs.Children.Add(ActionButton(titles[i],()=>ShowReport(index)));}
        ShowReport(0);dlg.ShowDialog();
    }
}