using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Threading.Tasks;

namespace Companion;

public partial class Shell
{
    async void NewPatron()
    {
        if(busy)return;
        busy=true;
        Dictionary<string,string[]> lists;
        Status.Text="Loading registration choices…";
        try {lists=await Task.Run(store.RegistrationLists);}
        catch {Status.Text="Cannot load intake choices. Check the Access clients and network.";return;}
        finally {busy=false;}
        Status.Text=store.Route(Page.Patrons);
        ShowRegistration(lists);
    }
    void ShowRegistration(Dictionary<string,string[]> lists,Action<Window> onReady=null)
    {
        var window=new Window{Owner=this,Title="New patron registration",Width=790,Height=765,MinHeight=490,MinWidth=640,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=Background,Foreground=Foreground,FontSize=14,
            MaxHeight=SystemParameters.WorkArea.Height};
        foreach(var key in Resources.Keys)window.Resources[key]=Resources[key];
        var layout=new DockPanel{Margin=new Thickness(24,18,24,18)};
        window.Content=layout;
        void DockTop(UIElement element){DockPanel.SetDock(element,Dock.Top);layout.Children.Add(element);}
        TextBlock Label(string text,double size=14,bool bold=false)=>new(){Text=text,FontSize=size,FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,3,0,6)};
        var step=Label(store.IsPractice?"PRACTICE   ·   STEP 1 OF 2":"NEW PATRON   ·   STEP 1 OF 2",12,true);DockTop(step);
        var heading=Label("Registration",26,true);
        DockTop(heading);
        var foot=new StackPanel{Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(foot,Dock.Bottom);layout.Children.Add(foot);
        var notice=Label("* Required");
        foot.Children.Add(notice);
        var bar=new WrapPanel{HorizontalAlignment=HorizontalAlignment.Right};foot.Children.Add(bar);
        var fields=new StackPanel{Margin=new Thickness(0,0,12,0)};
        var scroll=new ScrollViewer{Content=fields,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        layout.Children.Add(scroll);
        var inputs=new Dictionary<string,Func<string>>();
        var labels=new Dictionary<string,string>();
        System.Windows.Controls.Primitives.UniformGrid grid=null;
        void Section(string title){
                grid=new(){Columns=2};
            if(title.StartsWith("Optional")){
                fields.Children.Add(new Expander{Header=title,Content=grid,Foreground=Foreground,Margin=new Thickness(0,16,0,8)});
            }else{
                var header=Label(title,16,true);header.Margin=new Thickness(0,10,0,4);
                fields.Children.Add(header);fields.Children.Add(grid);
            }
        }
        void Add(string label,Control input){
            var cell=new StackPanel{Margin=new Thickness(0,3,12,6)};
            cell.Children.Add(Label(label));
            input.MinHeight=32;input.VerticalContentAlignment=VerticalAlignment.Center;
            System.Windows.Automation.AutomationProperties.SetName(input,label);
            cell.Children.Add(input);grid.Children.Add(cell);
        }
        void Input(string key,string label,int max=255){
            labels[key]=label.TrimEnd(' ','*');
            if(lists.TryGetValue(key,out var choices)){
                var box=new ComboBox{ItemsSource=new[]{""}.Concat(choices).ToArray(),Padding=new Thickness(6)};
                inputs[key]=()=>box.SelectedItem as string??"";
                Add(label,box);
            }else{
                var box=new TextBox{Padding=new Thickness(6),MaxLength=max,IsUndoEnabled=false};
                inputs[key]=()=>box.Text.Trim();
                Add(label,box);
                if(key=="FirstName")window.Loaded+=(_,_)=>box.Focus();
            }
        }
        Section("Identity");
        Input("FirstName","Legal first name *",50);Input("LastName","Legal last name *",50);
        Input("PreferredFirstName","Preferred first name");
        var birthday=new DatePicker{DisplayDateEnd=DateTime.Today};
        birthday.DateValidationError+=(_,e)=>{e.ThrowException=false;notice.Text="Check the date of birth.";};
        Add("Date of birth *",birthday);
        Input(Store.Referral,"How did you hear about the center? *");
        Section("Contact information");
        Input("PhoneNumber","Phone number",20);Input("email","Email");
        Section("Optional address");
        Input("Address","Street address");Input("City","City");Input("State","State");Input("ZipCode","ZIP code",5);
        Input("Community","Neighborhood");
        Section("Contact permission");
        CheckBox Consent(string label){
            var check=new CheckBox{Content=label,Foreground=Foreground,Margin=new Thickness(0,5,0,6)};
            grid.Children.Add(check);return check;
        }
        var messages=Consent("May leave phone messages");var email=Consent("May send email");var mail=Consent("May send mail");
        Section("Optional demographic information");
        Input("Ethnicity","Ethnicity");Input("Gender","Gender");Input("SexualOrientation","Sexual orientation");
        Input("HouseholdIncome","Household income");Input("HighestEducation","Highest education");
        Registration pending=null;
        bool working=false,uncertain=false;
        int? saved=null;
        var review=new StackPanel();
        void Back(){
            if(working || uncertain)return;
            step.Text=step.Text.Replace("2 OF 2","1 OF 2");pending=null;scroll.Content=fields;heading.Text="Registration";scroll.ScrollToTop();
            notice.Text="* Required";
            Buttons();
        }
        async void Review(){
            if(working || uncertain || pending!=null)return;
            if(birthday.SelectedDate==null){notice.Text="Enter the patron’s birth date.";birthday.Focus();return;}
            var entry=new Registration(inputs.ToDictionary(x=>x.Key,x=>x.Value()),birthday.SelectedDate.Value.Date,
                messages.IsChecked==true,email.IsChecked==true,mail.IsChecked==true);
            working=true;fields.IsEnabled=false;
            try{
                var data=Store.ValidateRegistration(entry,lists);
                notice.Text="Checking existing registrations…";
                if(await Task.Run(()=>store.RegistrationMatches(data["FirstName"],data["LastName"],entry.Birth))!=0)
                    throw new DuplicateRegistrationException();
                review.Children.Clear();
                void Row(string key,string val){
                    var line=new DockPanel{Margin=new Thickness(0,4,0,4)};
                    var caption=Label(key);caption.Width=250;line.Children.Add(caption);
                    line.Children.Add(Label(val,14,true));review.Children.Add(line);
                }
                foreach(var item in data.Where(x=>x.Value!="")) Row(labels[item.Key],item.Value);
                Row("Date of birth",entry.Birth.ToShortDateString());
                Row("Leave phone messages",entry.Messages?"Yes":"No");
                Row("Send email",entry.Email?"Yes":"No");Row("Send mail",entry.Mail?"Yes":"No");
                step.Text=step.Text.Replace("1 OF 2","2 OF 2");pending=entry;scroll.Content=review;scroll.ScrollToTop();heading.Text="Review registration";
                notice.Text=store.IsPractice?"Submit to the temporary practice database.":"Submit to intake for ID verification.";
                Buttons();
            }catch(ArgumentException e){notice.Text=e.Message;}
            catch{notice.Text="Unable to check existing records. Check the connection and try again.";}
            finally{fields.IsEnabled=true;working=false;}
        }
        async void Submit(){
            if(working || pending==null || uncertain)return;
            working=true;bar.IsEnabled=false;notice.Text="Submitting registration…";
            try{
                saved=await Task.Run(()=>store.Register(pending));
            }catch(ArgumentException e){notice.Text=e.Message;}
            catch(Exception e){
                uncertain=true;
                notice.Text=e is InvalidOperationException && e.Message.StartsWith("Backup missing")?e.Message:
                    "Submission could not be confirmed. Close and refresh Intake. Verify the record before trying again.";
                Buttons();
            }finally{working=false;bar.IsEnabled=true;}
            if(saved.HasValue)window.DialogResult=true;
        }
        void Buttons(){
            bar.Children.Clear();
            bar.Children.Add(ActionButton(uncertain?"Close":"Cancel",()=>{if(!working)window.Close();}));
            if(uncertain)return;
            if(pending!=null)bar.Children.Add(ActionButton("Back to edit",Back));
            var next=pending==null?Primary("Review registration",Review):Primary(store.IsPractice?"Submit practice registration":"Submit registration",Submit);

            bar.Children.Add(next);
        }
        Buttons();
        window.Closing+=(_,e)=>e.Cancel=working;
        window.PreviewKeyDown+=(_,e)=>{
            if(e.Key==Key.Escape && !working){e.Handled=true;window.Close();}
            if(e.Key==Key.S && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;if(pending==null)Review();}
        };
        if(store.IsPractice && onReady!=null){
            window.ShowInTaskbar=false;window.Opacity=0;window.ShowActivated=false;
            window.Loaded+=(_,_)=>onReady(window);
        }
        if(window.ShowDialog()==true && saved.HasValue)Load(Page.Intake,saved.Value.ToString(),true);
    }
}