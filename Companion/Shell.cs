using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Companion;

sealed record Preferences(double Width=1220,double Height=800,bool Dark=false,bool Compact=false,bool Maximized=false);
sealed class ViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    public string Heading {get; private set;}
    public string Timestamp {get; private set;}
    public string Note {get; private set;}
    public DataView Rows {get; private set;}
    public void Show(Page page,Result data=null)
    {
        Heading=page switch {Page.Issues=>"Patron issues",Page.Problems=>"Equipment problems",Page.Intake=>"Submitted intake",Page.Duplicates=>"Possible duplicates",Page.Activity=>"Workstation history",Page.Search=>"Search results",_=>page.ToString()};
        Rows=data?.Rows.DefaultView;
        Note=data?.Note??"";
        Timestamp=data==null?"":"Last refreshed  "+DateTime.Now.ToString("t");
        PropertyChanged?.Invoke(this,new PropertyChangedEventArgs(null));
    }
}

public partial class Shell : Window
{
    readonly Store store;
    readonly ViewModel model=new();
    readonly string settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CyberCenterCompanion","Settings","preferences.json");
    internal async Task Smoke()
    {
        if(!store.IsPractice)throw new InvalidOperationException("UI test requires practice.");
        Exception failed=null;
        ShowRegistration(store.RegistrationLists(),async dialog=>{
            try{
                var dock=(DockPanel)dialog.Content;
                var fields=(StackPanel)((ScrollViewer)dock.Children[dock.Children.Count-1]).Content;
                var inputs=fields.Children.OfType<System.Windows.Controls.Primitives.UniformGrid>()
                    .SelectMany(x=>x.Children.OfType<StackPanel>()).Select(cell=>cell.Children[1]).ToArray();
                ((TextBox)inputs[0]).Text="Practice";((TextBox)inputs[1]).Text="Registration";
                ((DatePicker)inputs[3]).SelectedDate=new DateTime(1980,1,1);
                ((ComboBox)inputs[4]).SelectedIndex=1;
                var bar=(WrapPanel)((StackPanel)dock.Children[2]).Children[1];
                void Next()=>((Button)bar.Children[bar.Children.Count-1]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Next();
                for(int i=0;i<200 && bar.Children.Count!=3;i++)await Task.Delay(25);
                if(bar.Children.Count!=3)throw new Exception("Review failed");
                Next();
                for(int i=0;i<200 && dialog.IsVisible;i++)await Task.Delay(25);
                if(dialog.IsVisible)throw new Exception("Submission failed");
            }catch(Exception ex){failed=ex;dialog.Close();}
        });
        while(busy)await Task.Delay(30);
        if(failed!=null)throw failed;
        if(store.RegistrationMatches("Practice","Registration",new DateTime(1980,1,1))!=1)throw new Exception("UI submission missing");
        foreach(var p in Enum.GetValues<Page>()){
            Load(p,p==Page.Search?"example01":"");
            while(busy) await Task.Delay(30);
            UpdateLayout();
            if(model.Rows==null || (p==Page.Dashboard && Cards.Children.Count!=5)) throw new Exception("Window failed: "+p+" "+Status.Text);
            if(p==Page.Patrons){
                SearchBox.Text="Practice Registration";FilterDirectory();
                if(model.Rows.Count!=1)throw new Exception("Name filter failed");
                GridView.SelectedIndex=0;
                if(SelectionBar.Visibility!=Visibility.Visible)throw new Exception("Missing selection actions");
                foreach(string term in new[]{"[","*","%","O'Brien","[a]","?"}){SearchBox.Text=term;FilterDirectory();}
                ClearSearch();
                if(model.Rows.Count<2 || SelectionBar.IsVisible)throw new Exception("Failed to clear search");
            }
            Theme.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Collapse.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }
    Page current;
    bool dark,compact,global,busy;
    string filter="";
    static SolidColorBrush ColorOf(string hex)=>new((Color)ColorConverter.ConvertFromString(hex));
    static Button ActionButton(string text,Action run)
    {
        var b=new Button {Content=text};
        b.Click+=(_,_)=>run();
        return b;
    }
    internal Shell(Store database)
    {
        store=database;
        InitializeComponent();
        Title+="   •   Companion 4";
        DataContext=model;
        Preferences prefs=new();
        try {if(File.Exists(settings)) prefs=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(settings))??new();}
        catch(Exception e) when(e is IOException or JsonException or UnauthorizedAccessException){}
        Width=Math.Clamp(prefs.Width,MinWidth,Math.Max(MinWidth,SystemParameters.WorkArea.Width));
        Height=Math.Clamp(prefs.Height,MinHeight,Math.Max(MinHeight,SystemParameters.WorkArea.Height));
        if(prefs.Maximized) WindowState=WindowState.Maximized;
        dark=prefs.Dark;compact=prefs.Compact;
        ApplyTheme();
        GridView.SelectionChanged+=(_,_)=>SelectionActions();
        SizeChanged+=(_,_)=>{if(narrow!=(ActualWidth<1060)){narrow=ActualWidth<1060;Navigation();}};
        narrow=Width<1060;
        GridView.PreviewMouseRightButtonDown+=(_,e)=>{
            if(e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(GridView,o) is DataGridRow r)r.IsSelected=true;
            else GridView.UnselectAll();
        };
        if(store.IsPractice) Title+="  —  PRACTICE";
        Collapse.Click+=(_,_)=>{
            bool small=compact||(narrow&&!expandNarrow);
            if(narrow){expandNarrow=small;compact=false;}else compact=!compact;
            Navigation();
        };
        Theme.Click+=(_,_)=>{dark=!dark;ApplyTheme();};
        Refresh.Click+=(_,_)=>Load(current,filter,false,"",openOnly);
        Reset.Click+=(_,_)=>ClearSearch();
        Go.Click+=(_,_)=>Search();
        quickFilter.Tick+=(_,_)=>FilterDirectory();
        SearchBox.TextChanged+=(_,_)=>{
            quickFilter.Stop();
            if(!busy&&!global&&current is Page.Patrons or Page.Intake)quickFilter.Start();
            Hint.Visibility=SearchBox.Text.Length==0?Visibility.Visible:Visibility.Hidden;
            Reset.Visibility=SearchBox.Text.Length>0 || global || filter!=""?Visibility.Visible:Visibility.Collapsed;
        };
        SearchBox.KeyDown+=(_,e)=>{if(e.Key==Key.Enter){Search();e.Handled=true;}};
        GridView.MouseDoubleClick+=(_,e)=>{if(e.OriginalSource is DependencyObject o && ItemsControl.ContainerFromElement(GridView,o) is DataGridRow) Details();};
        GridView.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Enter){e.Handled=true;Details();}};
        PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.F5){Load(current,filter,false,"",openOnly);e.Handled=true;}
            if(e.Key==Key.K && Keyboard.Modifiers==ModifierKeys.Control){
                global=true;SearchBox.Clear();Reset.Visibility=Visibility.Visible;Hint.Text="Search all patrons and computers";SearchBox.Focus();e.Handled=true;
            }
            if(e.Key==Key.Escape){
                if(SearchBox.IsKeyboardFocused || global)ClearSearch();
                else GridView.UnselectAll();
            }
        };

        Loaded+=async (_,_)=>{
            if(!Environment.GetCommandLineArgs().Contains("--check"))Load(Page.Dashboard);
            if(!store.IsPractice && await Task.Run(LabPolicy.Current)==Role.Administrator){
                adminVisible=true;Navigation();
            }
        };
        Closing+=(_,e)=>{
            if(Environment.GetCommandLineArgs().Contains("--check"))return;
            if(busy){e.Cancel=true;Status.Text="Waiting for the current operation to finish. Close again after refresh.";return;}
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(settings));
                File.WriteAllText(settings,JsonSerializer.Serialize(new Preferences(RestoreBounds.Width,RestoreBounds.Height,dark,compact,WindowState==WindowState.Maximized)));
            } catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){}
        };
    }
    void ShowGuide()
    {
        var body=new StackPanel{Margin=new Thickness(22)};
        try{
            foreach(var line in File.ReadLines(Path.Combine(AppContext.BaseDirectory,"README.md"))){
                if(string.IsNullOrWhiteSpace(line))continue;
                body.Children.Add(Line(line.TrimStart('#',' '),line.StartsWith("#")));
            }
            var guide=Dialog("Cyber Center Companion • Help",body);
            guide.Width=760;guide.Height=Math.Min(760,SystemParameters.WorkArea.Height);
            guide.ShowDialog();
        }catch{Status.Text="Cannot read the user guide in the application folder.";}
    }
    void Search()
    {
        if(!global && current is Page.Patrons or Page.Intake && model.Rows!=null){FilterDirectory();return;}
        var s=SearchBox.Text.Trim();
        var p=global || current is Page.Dashboard or Page.Duplicates?Page.Search:current;
        if(p==Page.Search && s==""){Status.Text="Enter a name, patron ID or computer.";return;}
        Load(p,s,false,"",p==current && openOnly);
    }
    async void Load(Page page,string term="",bool saved=false,string prefix="",bool only=false)
    {
        if(busy)return;
        quickFilter.Stop();
        busy=true;current=page;filter=term;global=false;openOnly=only;
        lastActivity=null;GridView.SelectedItem=null;SelectionActions();
        Subhead.Visibility=Empty.Visibility=Visibility.Collapsed;
        Loading.Visibility=Visibility.Visible;
        Connection.Fill=(Brush)Resources["Muted"];
        Navigation();model.Show(page);
        Home.Visibility=page==Page.Dashboard?Visibility.Visible:Visibility.Collapsed;
        ListFrame.Visibility=page==Page.Dashboard?Visibility.Collapsed:Visibility.Visible;
        Columns(page);
        Reset.Visibility=term.Length==0?Visibility.Collapsed:Visibility.Visible;
        SearchBox.Text=term;
        Hint.Text=page switch {
            Page.Activity=>"Exact computer name",Page.Workstations=>"Filter computers",
            Page.Issues=>"Patron, description or status",Page.Problems=>"Resource, description or status",
            Page.Patrons or Page.Intake=>"Name, username or patron ID",
            _=>"Search patrons and computers    Ctrl+K"
        };
        Accessible(SearchBox,Hint.Text);
        Actions.Children.Clear();Cards.Children.Clear();Quick.Children.Clear();Recent.Children.Clear();
        Status.Text="Loading records…";
        try {
            var result=await Task.Run(()=>store.Read(page,page is Page.Patrons or Page.Intake?"":term,only));
            if(page==Page.Dashboard) Dashboard(result,await Task.Run(()=>store.Read(Page.Activity)));
            else ControlsFor(page);
            if(page is Page.Patrons or Page.Intake)result.Rows.DefaultView.RowFilter=Matching(term);
            model.Show(page,result);
            int n=model.Rows.Count;
            Subhead.Text=page switch{
                Page.Workstations=>"Recorded events only · Availability unknown",
                Page.Duplicates=>"Same name and date of birth",
                Page.Issues or Page.Problems when only=>"Open only",
                Page.Activity when term!=""=>term+" · Latest 200 events",
                Page.Activity when n>=200=>"Latest 200 events",
                Page.Issues or Page.Problems when n>=150=>"Latest 150 records",
                _=>""
            };
            Subhead.Visibility=Subhead.Text==""?Visibility.Collapsed:Visibility.Visible;
            Connection.Fill=ColorOf(store.IsPractice?"#D08A16":"#17A283");
            Status.ToolTip=store.Route(page);
            Status.Text=prefix.Trim().TrimEnd('•').Trim();
            if(Status.Text=="")Status.Text=saved && page==Page.Intake?"Registration saved · ID "+term:saved?"Saved":store.IsPractice?"Practice · Changes discarded on exit":"Connected";
            if(page!=Page.Dashboard)Status.Text+="   ·   "+n.ToString("N0")+(n==1?" record":" records");
            if(n==0 && page!=Page.Dashboard){
                Empty.Text=term!=""?"No results. Try another search.":page==Page.Intake?"No intake forms waiting":only?"No open records":"No records yet";
                Empty.Visibility=Visibility.Visible;
            }
            if(n>0 && page!=Page.Dashboard)GridView.ScrollIntoView(model.Rows[0]);
        } catch(Exception ex){
            Status.Text=(saved?"Saved. ":"")+"Refresh failed. Check the connection and press F5.";
            Status.ToolTip=ex.GetType().Name+" "+ex.HResult.ToString("X");
            Connection.Fill=ColorOf("#CA4B39");
        } finally {Loading.Visibility=Visibility.Collapsed;busy=false;if(!global && SearchBox.Text!=term && page is Page.Patrons or Page.Intake)FilterDirectory();}
    }
    DataRow Selected => GridView.SelectedItem is DataRowView r?r.Row:null;
    void Details()
    {
        var row=Selected;
        if(row==null){Status.Text="Select a row first.";return;}
        if(current==Page.Intake){ProcessIntake();return;}
        if(current==Page.Duplicates){Load(Page.Patrons,row["FirstName"]+" "+row["LastName"]);return;}
        if(current==Page.Workstations){Load(Page.Activity,row[0].ToString());return;}
        if(current==Page.Search){Load(row[0].ToString()=="Computer"?Page.Activity:Page.Patrons,row[2].ToString());return;}
        var panel=new StackPanel{Margin=new Thickness(24)};
        foreach(DataColumn col in row.Table.Columns){
            if(row.IsNull(col)||string.IsNullOrWhiteSpace(row[col].ToString()))continue;
            panel.Children.Add(new TextBlock{Text=Caption(col.ColumnName),FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,12,0,4)});
            panel.Children.Add(new TextBox{Text=row.IsNull(col)?"—":row[col].ToString(),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,BorderThickness=new Thickness(0),Background=Brushes.Transparent,Foreground=Foreground});
        }
        Dialog(model.Heading,panel).ShowDialog();
    }
    Window Dialog(string title,StackPanel body){
        var dialog=new Window{Title=title,Owner=this,Width=500,Height=540,WindowStartupLocation=WindowStartupLocation.CenterOwner,
        Background=Background,Foreground=Foreground,FontSize=15,Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto}};
        foreach(var key in Resources.Keys)dialog.Resources[key]=Resources[key];
        return dialog;
    }
    void Editor(DataRow row,Page? target=null,string pc=null)
    {
        try {EditRecord(row,target??current,pc);}
        catch {Status.Text="Cannot load this editor. Check the Access connection and refresh.";}
    }
    void EditRecord(DataRow row,Page page,string pc)
    {
        var body=new StackPanel{Margin=new Thickness(24)};
        var title=page==Page.Patrons?(row==null?"New patron":"Edit contact • "+row["FirstName"]+" "+row["LastName"]+" (#"+row["ClientID"]+")"):
            page==Page.Problems?(row==null?"Report equipment problem":"Troubleshooting • #"+row["ID"]):model.Heading;
        var dlg=Dialog((store.IsPractice?"Practice • ":"Live • ")+title,body);

        if(page==Page.Problems && row!=null)body.Children.Add(new TextBlock{Text=row["Affected_Resource"]+" • "+row["Problem_Description"],TextWrapping=TextWrapping.Wrap});
        var inputs=new List<Func<string>>();
        foreach(var field in store.Fields(page,row==null)){
            body.Children.Add(new TextBlock{Text=Caption(field.Name),Margin=new Thickness(0,8,0,4)});
            var value=row?[field.Name].ToString()??(field.Name=="Patron" && pc!=null?pc:field.Name=="Problem_Description" && !string.IsNullOrEmpty(pc)?pc+" • ":"");
            if(field.Choices==null){
                var text=new TextBox{Text=value,Padding=new Thickness(6),MaxLength=field.Size,TextWrapping=TextWrapping.Wrap,AcceptsReturn=field.Size>255};
                body.Children.Add(text);inputs.Add(()=>text.Text);
            } else {
                var box=new ComboBox{ItemsSource=field.Choices,SelectedItem=field.Name=="Affected_Resource"?field.Choices.FirstOrDefault(x=>string.Equals(x,pc,StringComparison.OrdinalIgnoreCase)):row==null?field.Choices[0]:value,Padding=new Thickness(6)};
                body.Children.Add(box);inputs.Add(()=>box.Text);
            }
        }
        var error=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,10)};
        body.Children.Add(error);
        bool locked=false;
        void Save(){
            if(locked)return;
            try{
                var values=inputs.Select(f=>f()).ToArray();
                if(page==Page.Problems && pc!=null && values.Last().Trim()==pc+" •")throw new ArgumentException("Describe the problem.");
                if(!store.IsPractice && MessageBox.Show(dlg,"Save these changes to the shared database?",title,MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
                store.Save(page,row,values);dlg.DialogResult=true;
            }
            catch(ArgumentException e){error.Text=e.Message;}
            catch(InvalidOperationException e){locked=true;error.Text=e.Message;}
            catch{locked=true;error.Text="Save outcome uncertain. Cancel and refresh to verify before retrying.";}
        }
        var buttons=new WrapPanel();
        buttons.HorizontalAlignment=HorizontalAlignment.Right;buttons.Children.Add(ActionButton("Cancel",dlg.Close));buttons.Children.Add(Primary("Save",Save));
        body.Children.Add(buttons);
        dlg.PreviewKeyDown+=(_,e)=>{if(e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Save();}if(e.Key==Key.Escape)dlg.Close();};
        if(dlg.ShowDialog()==true)Load(page,row==null?"":filter,true,"",page==current && openOnly && row!=null);
    }
}