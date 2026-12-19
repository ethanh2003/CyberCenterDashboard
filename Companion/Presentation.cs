using System;
using System.Data;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Companion;

public partial class Shell
{
    static void Accessible(Control control,string name)=>System.Windows.Automation.AutomationProperties.SetName(control,name);
    static Button Primary(string label,Action run){
        var b=ActionButton(label,run);
        b.Background=ColorOf("#087364");b.Foreground=Brushes.White;
        b.BorderBrush=Brushes.Transparent;b.FontWeight=FontWeights.SemiBold;
        return b;
    }
    static TextBlock Symbol(string code,int size=16)=>new(){Text=code,FontFamily=new FontFamily("Segoe MDL2 Assets"),FontSize=size,VerticalAlignment=VerticalAlignment.Center};
    TextBlock Muted(string text)=>new(){Text=text,Foreground=(Brush)Resources["Muted"],VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
    void ApplyTheme(){
        void Set(string key,string light,string night)=>Resources[key]=ColorOf(dark?night:light);
        Set("Canvas","#F5F7F9","#101B24");Set("Card","#FFFFFF","#192B36");Set("Ink","#172C36","#F0F6FB");
        Set("Muted","#536773","#B5CAD5");Set("Soft","#EDF2F5","#223946");Set("Alternate","#FBFCFD","#1B303B");
        Set("Edge","#DFE6EB","#34505D");Set("Accent","#096C60","#75E2CD");Set("SelectedFill","#D4F2EB","#185449");
        Theme.Content=dark?"\uE706":"\uE708";
        Theme.ToolTip=dark?"Light mode":"Dark mode";Accessible(Theme,Theme.ToolTip.ToString());
        Badge.Background=store.IsPractice?ColorOf(dark?"#533F29":"#FFF1D6"):(Brush)Resources["SelectedFill"];
        Mode.Foreground=store.IsPractice?ColorOf(dark?"#FFDB90":"#88510B"):(Brush)Resources["Accent"];
        Mode.Text=store.IsPractice?"Practice":"Live";
        Badge.ToolTip=store.IsPractice?"Practice data is discarded on exit.":"Changes affect shared records.";
        if(current==Page.Dashboard && model.Rows!=null && lastActivity!=null)Dashboard(new(model.Rows.Table,""),lastActivity);
    }

    bool narrow,expandNarrow,adminVisible;
    void Navigation(){
        bool small=compact||(narrow && !expandNarrow);
        Side.Width=small?76:212;
        StackPanel Label(string glyph,string caption){
            var panel=new StackPanel{Orientation=Orientation.Horizontal};
            var icon=Symbol(glyph,17);icon.Width=23;panel.Children.Add(icon);
            if(!small)panel.Children.Add(new TextBlock{Text=caption,Margin=new Thickness(8,0,0,0),VerticalAlignment=VerticalAlignment.Center});
            return panel;
        }
        Collapse.Content=Label("\uE700","Cyber Center");
        Nav.Children.Clear();Tools.Children.Clear();
        void Link(string glyph,string title,Action run,Page? page=null,bool footer=false){
            var b=ActionButton("",run);b.Content=Label(glyph,title);b.ToolTip=title;Accessible(b,title);
            b.Padding=new Thickness(12,8,4,8);b.Margin=new Thickness(1,1,1,1);
            b.Foreground=page==current?Brushes.White:ColorOf("#D6E2E7");
            b.Background=page==current?ColorOf("#15695F"):Brushes.Transparent;b.BorderBrush=Brushes.Transparent;
            b.HorizontalContentAlignment=HorizontalAlignment.Left;(footer?Tools:Nav).Children.Add(b);
        }
        void Group(string name){
            if(small){Nav.Children.Add(new Border{Height=1,Margin=new Thickness(6,7,6,7),Background=ColorOf("#36505A")});return;}
            Nav.Children.Add(new TextBlock{Text=name,Foreground=ColorOf("#A0B9C3"),FontSize=11,FontWeight=FontWeights.SemiBold,Margin=new Thickness(14,15,0,5)});
        }
        void Tab(string glyph,string name,Page p)=>Link(glyph,name,()=>Load(p),p);
        Tab("\uE80F","Dashboard",Page.Dashboard);
        Group("PATRONS");
        Tab("\uE716","Patrons",Page.Patrons);Tab("\uE896","Intake",Page.Intake);
        Tab("\uE7BA","Patron issues",Page.Issues);
        if(!store.IsPractice)Link("\uE77B","Account search",AccountSearch);
        Tab("\uE8C8","Duplicates",Page.Duplicates);
        Group("LAB");
        Tab("\uE7F4","Workstations",Page.Workstations);Link("\uE9E9","Lab controls",Lab);
        Tab("\uE90F","Equipment log",Page.Problems);Tab("\uE81C","History",Page.Activity);
        Group("TOOLS");
        Link("\uE9D2","Statistics",Statistics);if(store.IsPractice || adminVisible)Link("\uE713","Administration",Administration);
        Link("\uE897","Help",ShowGuide,null,true);
    }
    Result lastActivity;
    void Dashboard(Result result,Result activity){
        lastActivity=activity;
        Cards.Children.Clear();Recent.Children.Clear();Quick.Children.Clear();Actions.Children.Clear();
        Actions.Children.Add(ActionButton("Lab controls",Lab));Actions.Children.Add(Primary("+  New patron",NewPatron));
        void Card(int index,string label,string glyph,Page page){
            int count=(int)result.Rows.Rows[index][1];
            var b=ActionButton("",()=>Load(page,"",false,"",page is Page.Issues or Page.Problems));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.Padding=new Thickness(13,14,13,13);
            b.Margin=new Thickness(4,0,4,0);b.ToolTip=label;Accessible(b,label+" "+count);
            var box=new StackPanel();var header=new DockPanel();var icon=Symbol(glyph,18);
            icon.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
            header.Children.Add(icon);
            var arrow=Symbol("\uE76C",11);arrow.HorizontalAlignment=HorizontalAlignment.Right;arrow.SetResourceReference(TextBlock.ForegroundProperty,"Muted");
            header.Children.Add(arrow);box.Children.Add(header);
            box.Children.Add(new TextBlock{Text=count.ToString("N0"),FontWeight=FontWeights.SemiBold,FontSize=28,Margin=new Thickness(0,9,0,0)});
            var description=Muted(label);description.FontSize=13;description.TextWrapping=TextWrapping.Wrap;box.Children.Add(description);
            b.Content=box;Cards.Children.Add(b);
        }
        Card(1,"Pending intake","\uE896",Page.Intake);
        Card(3,"Open issues","\uE7BA",Page.Issues);
        Card(4,"Open problems","\uE90F",Page.Problems);
        Card(0,"Patrons","\uE716",Page.Patrons);
        Card(2,"Workstations","\uE7F4",Page.Workstations);
        var history=ActionButton("View history",()=>Load(Page.Activity));history.SetResourceReference(Button.ForegroundProperty,"Accent");Quick.Children.Add(history);
        foreach(var row in activity.Rows.AsEnumerable().Where(r=>!r.IsNull(0)).DistinctBy(r=>r[0]).Take(6)){
            var pc=row[0].ToString();
            var b=ActionButton("",()=>Load(Page.Activity,pc));
            b.HorizontalContentAlignment=HorizontalAlignment.Stretch;b.BorderBrush=Brushes.Transparent;
            b.Margin=new Thickness(0,2,0,2);b.Padding=new Thickness(10,9,10,9);Accessible(b,pc+" history");
            var line=new DockPanel();
            var icon=Symbol("\uE7F4");icon.Width=32;icon.SetResourceReference(TextBlock.ForegroundProperty,"Accent");
            line.Children.Add(icon);
            line.Children.Add(new TextBlock{Text=pc,Width=154,VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
            var arrow=Symbol("\uE76C",11);arrow.Margin=new Thickness(16,0,0,0);DockPanel.SetDock(arrow,Dock.Right);line.Children.Add(arrow);
            string stamp=row[1] is DateTime when?when.ToString(when.Date==DateTime.Today?"t":"MMM d, yyyy   h:mm tt"):"";
            var time=Muted(stamp);DockPanel.SetDock(time,Dock.Right);line.Children.Add(time);
            line.Children.Add(Muted(row[2].ToString()));b.Content=line;Recent.Children.Add(b);
        }
        if(Recent.Children.Count==0)Recent.Children.Add(Line("No activity recorded."));
    }

    static string Caption(string field)=>field switch{
        "ClientID"=>"Patron ID","FirstName"=>"First name","LastName"=>"Last name","UserName"=>"Username",
        "IntakeStatus"=>"Status","IntakeDate"=>"Registered","PhoneNumber"=>"Phone","email"=>"Email",
        "ComputerName"=>"Computer","LastEvent"=>"Last event","LastLogin"=>"Last login","LastLogout"=>"Last logout",
        "EventTimeStamp"=>"Recorded","SessionMinutes"=>"Minutes","Issue_Date"=>"Reported","Reported_By"=>"Reported by",
        "Affected_Resource"=>"Equipment","Reported_Date"=>"Reported","Problem_Description"=>"Problem",
        "Problem_Resolution"=>"Resolution notes","Resovled_By"=>"Resolved by","Resolved_Date"=>"Resolved",
        "Patron"=>"Patron username","DOB"=>"Birth date","UserID"=>"Username","AccountStatus"=>"Account status",
        "LastLogon"=>"Last sign-in","PreferredFirstName"=>"Preferred name",_=>field.Replace('_',' ')
    };
    void Columns(Page page){
        GridView.Columns.Clear();
        void Col(string key,double weight=1,string title=null,bool date=false){
            var style=new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,TextTrimming.CharacterEllipsis));
            if(key is "LastName" or "ComputerName" or "Name" or "Affected_Resource")
                style.Setters.Add(new Setter(TextBlock.FontWeightProperty,FontWeights.SemiBold));
            var binding=new Binding("["+key+"]"){Mode=BindingMode.OneWay,TargetNullValue="—"};
            if(date)binding.StringFormat=key=="IntakeDate" && page==Page.Patrons?"MMM d, yyyy":"M/d/yy h:mm tt";
            GridView.Columns.Add(new DataGridTextColumn{Binding=binding,Header=title??Caption(key),SortMemberPath=key,ElementStyle=style,
                Width=new DataGridLength(weight,DataGridLengthUnitType.Star),MinWidth=date?132:weight<.8?70:96});
        }
        switch(page){
            case Page.Patrons:case Page.Intake:
                Col("ClientID",.65,"ID");Col("FirstName");Col("LastName",1.1);
                if(page==Page.Patrons){Col("UserName",1.25);Col("IntakeStatus",1.16);}
                Col("IntakeDate",1.15,page==Page.Intake?"Submitted":"Registered",true);break;
            case Page.Activity:Col("ComputerName");Col("EventTimeStamp",1.3,null,true);Col("Event",1.7);Col("UserName",1.1);Col("SessionMinutes",.65);break;
            case Page.Workstations:Col("ComputerName");Col("LastEvent",1.3,null,true);Col("LastLogin",1.3,null,true);Col("LastLogout",1.3,null,true);break;
            case Page.Problems:Col("ID",.5);Col("Affected_Resource",1.15);Col("Problem_Description",2);Col("Status");Col("Reported_Date",1.35,null,true);break;
            case Page.Issues:Col("ID",.5);Col("Patron",1.15,"Patron");Col("Description",1.7);Col("Severity",.85);Col("Status",1.05);Col("Issue_Date",1.25,null,true);break;
            case Page.Duplicates:Col("FirstName");Col("LastName");Col("Matches");break;
            case Page.Search:Col("Type");Col("Name",2);Col("Identifier",1,"ID or name");break;
        }
    }
    readonly System.Windows.Threading.DispatcherTimer quickFilter=new(){Interval=TimeSpan.FromMilliseconds(150)};
    static string Matching(string term){
        term=term.Trim();
        if(term=="")return "";
        var pattern=string.Concat(term.Select(ch=>ch switch{
            '\''=>"''",'['=>"[[]",']'=>"[]]",'*'=>"[*]",'%'=>"[%]",_=>ch.ToString()
        }));
        var exact=term.Replace("'","''");
        return $"(IsNull(FirstName,'') + ' ' + IsNull(LastName,'')) LIKE '*{pattern}*' OR UserName LIKE '*{pattern}*' OR Convert(ClientID,'System.String')='{exact}'";
    }
    void FilterDirectory(){
        quickFilter.Stop();
        if(global || model.Rows==null || current is not (Page.Patrons or Page.Intake))return;
        filter=SearchBox.Text.Trim();
        GridView.UnselectAll();
        model.Rows.RowFilter=Matching(filter);
        int n=model.Rows.Count;
        if(n>0)GridView.ScrollIntoView(model.Rows[0]);
        Empty.Visibility=n==0?Visibility.Visible:Visibility.Collapsed;
        Empty.Text=filter==""?"No intake forms waiting":"No results. Try another search.";
        Reset.Visibility=SearchBox.Text.Length==0?Visibility.Collapsed:Visibility.Visible;
        Status.Text=(store.IsPractice?"Practice · Changes discarded on exit":"Connected")+"   ·   "+n.ToString("N0")+(n==1?" record":" records");
    }
    void ClearSearch(){
        if(current is Page.Patrons or Page.Intake && model.Rows!=null){
            global=false;Hint.Text="Name, username or patron ID";SearchBox.Clear();FilterDirectory();SearchBox.Focus();
        }else Load(current==Page.Search?Page.Dashboard:current,"",false,"",openOnly);
    }
    bool openOnly;
    void ControlsFor(Page p){
        Actions.Children.Clear();
        if(p is Page.Issues or Page.Problems){
            Actions.Children.Add(ActionButton(openOnly?"Show all":"Open only",()=>Load(p,filter,false,"",!openOnly)));
            if(p==Page.Issues)Actions.Children.Add(Primary("+  New issue",()=>Editor(null)));
            else Actions.Children.Add(Primary("+  Report problem",()=>Editor(null)));
        }
        if(p is Page.Patrons or Page.Intake)Actions.Children.Add(Primary("+  New patron",NewPatron));
        if(p is Page.Workstations or Page.Activity){
            Actions.Children.Add(ActionButton("Report problem",()=>Editor(null,Page.Problems,Selected?["ComputerName"].ToString())));
            Actions.Children.Add(Primary("Lab controls",Lab));
        }
    }
    void SelectionActions(){
        var row=Selected;
        GridView.ContextMenu=null;
        RowActions.Children.Clear();
        SelectionBar.Visibility=row==null?Visibility.Collapsed:Visibility.Visible;
        if(row==null)return;
        RowLabel.Text=current switch{
            Page.Patrons or Page.Intake or Page.Duplicates=>row["FirstName"]+" "+row["LastName"],
            Page.Workstations or Page.Activity=>row["ComputerName"].ToString(),
            Page.Search=>row["Name"].ToString(),_=>"#"+row["ID"]};
        void Add(string label,Action act,bool primary=false)=>RowActions.Children.Add(primary?Primary(label,act):ActionButton(label,act));
        var more=new ContextMenu();
        GridView.ContextMenu=null;
        void Option(string label,Action act,bool danger=false){
            var item=new MenuItem{Header=label,Padding=new Thickness(10,7,10,7)};
            if(danger)item.Foreground=ColorOf("#AD303C");
            item.Click+=(_,_)=>act();more.Items.Add(item);
        }
        void Copy(string key){
            try{Clipboard.SetText(row[key].ToString());Status.Text="Copied "+Caption(key).ToLowerInvariant()+".";}
            catch{Status.Text="Clipboard unavailable.";}
        }
        if(current is Page.Patrons or Page.Intake){
            if(!string.IsNullOrWhiteSpace(row["UserName"].ToString())){
                if(!store.IsPractice)Add("Account overview",AccountOverview);
                Option("Copy username",()=>Copy("UserName"));
                if(!store.IsPractice)Option("Repair account list",RepairSnapshot);
            }
            Add("Edit contact",()=>Editor(row,Page.Patrons));
            Option("Delete patron…",DeleteUnlinked,true);
        }
        if(current is Page.Workstations or Page.Activity){
            Add("Related problems",()=>Load(Page.Problems,row["ComputerName"].ToString()));
            Option("Copy computer name",()=>Copy("ComputerName"));
        }
        if(current is Page.Problems or Page.Issues){
            Add("Details",Details);
            Add(current==Page.Issues?"Edit issue":"Update problem",()=>Editor(row),true);
        }else Add(current switch {Page.Workstations=>"View history",Page.Intake=>"Process intake",Page.Duplicates=>"Review matches",Page.Search=>"Open",_=>"Details"},Details,true);
        if(more.Items.Count>0){
            var button=ActionButton("More  ▾",()=>{});
            button.ContextMenu=more;
            GridView.ContextMenu=more;
            button.Click+=(_,_)=>{more.PlacementTarget=button;more.Placement=System.Windows.Controls.Primitives.PlacementMode.Top;more.IsOpen=true;};
            RowActions.Children.Add(button);
        }
    }
}