using System;
using System.Data;
using System.Data.OleDb;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Companion;

sealed partial class Store
{
    internal DataRow LinkedRegistration(PatronAccount account)
    {
        if(IsPractice || account==null || !account.Standard)return null;
        using var c=Open(Page.Patrons);
        var rows=Query(c,"SELECT ClientID FROM ClientMainInfo WHERE UserName=? AND IntakeStatus='Account Created'",account.User);
        if(rows.Rows.Count!=1)return null;
        var row=Submission((int)rows.Rows[0][0]);
        return account.Matches(row) && account.User.Equals(PatronAccount.Candidate(row),StringComparison.OrdinalIgnoreCase)?row:null;
    }
    internal (PatronAccount Directory,DataTable Issues,DataTable Activity,int CacheCount) AccountOverview(string user)
    {
        if(IsPractice || string.IsNullOrWhiteSpace(user))throw new InvalidOperationException();
        using var c=new OleDbConnection(new OleDbConnectionStringBuilder{
            Provider="Microsoft.ACE.OLEDB.12.0",DataSource=Volunteer,["Mode"]="Read",["OLE DB Services"]=-2
        }.ConnectionString);
        c.Open();
        return (
            PatronAccount.Lookup(user),
            Query(c,"SELECT TOP 30 ID,Issue_Date,Severity,[Status],[Description] FROM IssueLog WHERE Patron=? ORDER BY Issue_Date DESC",user),
            Query(c,"SELECT TOP 50 ComputerName,EventTimeStamp,[Event],SessionMinutes FROM WorkstationEvents WHERE UserName=? ORDER BY EventTimeStamp DESC",user),
            (int)Query(c,"SELECT Count(*) FROM ADData WHERE UserID=?",user).Rows[0][0]
        );
    }
}

public partial class Shell
{
    void AccountSearch()
    {
        if(busy||store.IsPractice)return;
        var body=new StackPanel{Margin=new Thickness(20)};
        var dialog=Dialog("Patron account search",body);dialog.Height=255;
        body.Children.Add(Line("Full patron username",true));
        var input=new TextBox{MaxLength=20,Padding=new Thickness(8)};
        body.Children.Add(input);
        var search=ActionButton("Look up account",()=>{if(PatronAccount.Valid(input.Text.Trim())){dialog.Close();LookupAccount(input.Text.Trim());}
            else MessageBox.Show(dialog,"Enter a full username such as first.last.");});
        search.IsDefault=true;body.Children.Add(search);dialog.Loaded+=(_,_)=>input.Focus();dialog.ShowDialog();
    }
    void AccountOverview()
    {
        if(busy||store.IsPractice)return;
        string user=Selected?["UserName"].ToString();
        if(string.IsNullOrWhiteSpace(user)){Status.Text="Select a patron with an assigned username.";return;}
        LookupAccount(user);
    }
    async void LookupAccount(string user){
        if(busy||store.IsPractice)return;
        busy=true;
        try{
            var data=await Task.Run(()=>store.AccountOverview(user));
            var registration=await Task.Run(()=>store.LinkedRegistration(data.Directory));
            var body=new StackPanel{Margin=new Thickness(20)};
            var dlg=Dialog("Patron account   •   "+user,body);
            dlg.Width=Math.Min(890,SystemParameters.WorkArea.Width);
            dlg.Height=Math.Min(820,SystemParameters.WorkArea.Height);
            var actions=new WrapPanel();
            actions.Children.Add(ActionButton("Report issue",()=>{dlg.Close();Editor(null,Page.Issues,user);}));
            actions.Children.Add(ActionButton("Copy username",()=>{try{Clipboard.SetText(user);}catch{Status.Text="Clipboard unavailable.";}}));
            body.Children.Add(actions);

            void Table(string heading,DataTable rows,int height){
                if(rows.Rows.Count==0)return;
                body.Children.Add(Line(heading,true));
                body.Children.Add(new DataGrid{ItemsSource=rows.DefaultView,IsReadOnly=true,CanUserAddRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,
                    RowBackground=Background,Foreground=Foreground,Background=Background,GridLinesVisibility=DataGridGridLinesVisibility.None,
                    Height=height,MaxColumnWidth=340});
            }
            if(data.Directory is PatronAccount account){
                body.Children.Add(Line(account.Given+" "+account.Last+"  •  "+(account.Enabled?"Enabled":"Disabled"),true));
                if(registration!=null){
                    int client=(int)registration["ClientID"];
                    actions.Children.Add(ActionButton("View photo",()=>ShowPhoto(dlg,account,client,false)));
                    if(LabPolicy.Current()==Role.Administrator)
                        actions.Children.Add(ActionButton("Pending ID",()=>ShowPhoto(dlg,account,client,true)));
                    var controls=new WrapPanel();
                    var password=new PasswordBox{MaxLength=128,Padding=new Thickness(6),Width=180,ToolTip="Temporary password"};
                    var result=Line("");
                    bool changing=false;
                    dlg.Closing+=(_,e)=>e.Cancel=changing;
                    async void Change(bool? enable){
                        if(changing)return;
                        using var secret=password.SecurePassword;
                        if(enable==null && secret.Length==0){result.Text="Enter a temporary password first.";return;}
                        var action=enable==null?"Reset password and require a change on next sign-in for":enable==true?"Enable":"Disable";
                        if(MessageBox.Show(dlg,action+" "+user+"? Verify the patron identity and approval first.",
                            "Confirm account change",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
                        changing=true;body.IsEnabled=false;
                        try{
                            await Task.Run(()=>{
                                var latest=store.LinkedRegistration(account);
                                if(latest==null || !Equals(latest["ClientID"],registration["ClientID"]))throw new InvalidOperationException();
                                account.Maintain(latest,enable,secret);
                            });
                            result.Text="Change accepted. Reopen the account to refresh its details.";
                        }catch{result.Text="Change unconfirmed. Verify account status and permissions before retrying.";}
                        finally{password.Clear();changing=false;body.IsEnabled=true;controls.IsEnabled=false;}
                    }
                    controls.Children.Add(ActionButton(account.Enabled?"Disable account":"Enable account",()=>Change(!account.Enabled)));
                    if(account.Enabled){
                        controls.Children.Add(Line("Temporary password"));
                        controls.Children.Add(password);
                        controls.Children.Add(ActionButton("Reset password",()=>Change(null)));
                    }
                    body.Children.Add(new Expander{Header="Manage sign-in",Foreground=Foreground,Content=controls,Margin=new Thickness(5,8,0,3)});body.Children.Add(result);
                }else body.Children.Add(Line("Read only • Identity, membership or account settings require administrator review."));
                body.Children.Add(Line("Username   "+account.User+"     Last sign-in (approx.)   "+(account.LastLogon?.ToString("g")??"Unknown")));
            }else body.Children.Add(Line("No matching Windows account in the patron directory."));
            body.Children.Add(Line("Intake and printing",true));
            body.Children.Add(Line((registration==null?"Registration link needs review":"Linked registration #"+registration["ClientID"])+"   •   "+
                (data.CacheCount==1?"In volunteer account list":data.CacheCount==0?"Missing from volunteer account list":"Duplicate account-list entries")));
            if(data.Directory is PatronAccount login){
                body.Children.Add(Line(login.PasswordChangePending==true?"Password change required at sign-in.":
                    login.PasswordChangePending==false?"No mandatory password change pending.":"Password change status unavailable."));
                body.Children.Add(Line(login.Logons>0 || login.LastLogon.HasValue?"A Windows sign-in has been recorded.":"No sign-in recorded on the directory server checked."));
            }
            body.Children.Add(new Expander{Header="Missing from Print Manager?",Foreground=Foreground,Margin=new Thickness(5,6,0,8),
                Content=Line("The patron usually appears after their first print. If still missing, ask the print administrator to check the queue and import policy.")});
            Table("Recent patron issues",data.Issues,160);
            Table("Latest 50 workstation events",data.Activity,240);
            busy=false;
            dlg.ShowDialog();
        }catch{Status.Text="Account overview unavailable. Check the domain connection and permissions.";}
        finally{busy=false;}
    }
}