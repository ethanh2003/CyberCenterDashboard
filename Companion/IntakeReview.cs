using System;
using System.Data;
using System.Data.OleDb;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;

namespace Companion;

sealed partial class Store
{
    internal static readonly string[] IdTypes=["Legal ID","Photo","Something Else","None"];
    public DataRow Submission(int id)
    {
        using var c=Open(Page.Patrons);
        var rows=Query(c,@"SELECT ClientID,FirstName,LastName,PreferredFirstName,DOB,IntakeDate,IntakeStatus,UserName,
            CTCStaff,TypeofID,email,PhoneNumber,Address,City,[State],ZipCode,Community,[Learned about the center],
            PhoneMessages,ReceiveEmail,ReceiveMail FROM ClientMainInfo WHERE ClientID=?",id);
        if(rows.Rows.Count!=1)throw new InvalidOperationException("Registration no longer exists.");
        return rows.Rows[0];
    }

    public void VerifySubmission(DataRow row,string staff,string type,System.Security.SecureString temporary=null)
    {
        staff=staff.Trim();
        if(staff.Length==0 || staff.Length>50 || staff.Any(char.IsControl) || !IdTypes.Contains(type))
            throw new ArgumentException("Provide the staff member’s initials and select an ID type.");
        if(!row.IsNull("UserName") || (string)row["IntakeStatus"]!="Submitted" || row.IsNull("DOB")
            || string.IsNullOrWhiteSpace(row["FirstName"].ToString()) || string.IsNullOrWhiteSpace(row["LastName"].ToString()))
            throw new InvalidOperationException("Review this pending registration before continuing.");
        bool create=IsPractice||temporary!=null;
        string candidate=PatronAccount.Candidate(row);
        using var reservation=ReserveSubmission();
        if(create && (candidate==null || RegistrationMatches(row["FirstName"].ToString(),row["LastName"].ToString(),(DateTime)row["DOB"])!=1))
            throw new ArgumentException("Resolve the duplicate or invalid name before processing.");
        using var c=Open(Page.Patrons,true);
        using var tx=c.BeginTransaction();
        using var cmd=c.CreateCommand();
        cmd.Transaction=tx;
        cmd.Parameters.Add("staff",OleDbType.VarWChar,50).Value=staff;
        cmd.Parameters.Add("type",OleDbType.VarWChar,255).Value=type;
        if(create){
            using var collision=new OleDbCommand("SELECT Count(*) FROM ClientMainInfo WHERE UserName=?",c,tx);
            collision.Parameters.AddWithValue("login",candidate);
            if((int)collision.ExecuteScalar()!=0)throw new ArgumentException("Username already assigned. Review the patron directory.");
            cmd.Parameters.Add("user",OleDbType.VarWChar,100).Value=candidate;
        }
        string where="[UserName] Is Null AND [IntakeStatus]='Submitted'";
        foreach(var key in new[]{"ClientID","FirstName","LastName","PreferredFirstName","DOB","IntakeDate","CTCStaff","TypeofID","email","PhoneNumber","Address","City","State","ZipCode","Community","Learned about the center","PhoneMessages","ReceiveEmail","ReceiveMail"}){
            if(row.IsNull(key)){where+=$" AND [{key}] Is Null";continue;}
            where+=row[key] is string?$" AND StrComp([{key}],?,0)=0":$" AND [{key}]=?";
            if(row[key] is DateTime)cmd.Parameters.Add(key,OleDbType.Date).Value=row[key];
            else cmd.Parameters.AddWithValue(key,row[key]);
        }
        var disposition=create?", IntakeStatus='Account Created', UserName=?, UserNameDate=Now()":"";
        cmd.CommandText="UPDATE ClientMainInfo SET CTCStaff=?,TypeofID=?"+disposition+" WHERE "+where;
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("Registration changed. Refresh before continuing.");
        try{
            if(create && !IsPractice)PatronAccount.Create(row,staff,temporary);
            tx.Commit();
        }catch(Exception ex){
            throw new InvalidOperationException("Verify the directory and registration before retrying.",ex);
        }
    }
}

public partial class Shell
{
    async void ProcessIntake()
    {
        if(busy)return;
        if(Selected==null){Status.Text="Select a submitted intake first.";return;}
        int id=(int)Selected["ClientID"];
        busy=true;
        bool refreshing=false;
        try{
            var row=await Task.Run(()=>store.Submission(id));
            if(row["IntakeStatus"].ToString()!="Submitted" || !row.IsNull("UserName")){
                Status.Text="Already processed or assigned. Refresh the queue.";return;
            }
            var body=new StackPanel{Margin=new Thickness(22)};
            var dlg=Dialog("Process intake   •   #"+id,body);
            dlg.Width=630;dlg.Height=Math.Min(790,SystemParameters.WorkArea.Height);
            void Line(string text,bool heading=false){
                if(string.IsNullOrWhiteSpace(text))return;
                body.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,heading?12:3,0,4),
                    FontWeight=heading?FontWeights.SemiBold:FontWeights.Normal,FontSize=heading?16:14});
            }
            Line(row["FirstName"]+" "+row["LastName"],true);
            Line((row["PreferredFirstName"].ToString()==row["FirstName"].ToString()?"":"Preferred name   "+row["PreferredFirstName"]+"     •     ")+"Birth date   "+(row.IsNull("DOB")?"Missing":((DateTime)row["DOB"]).ToShortDateString()));
            Line("Submitted   "+row["IntakeDate"]+"     •     Referral   "+row[Store.Referral]);
            Line(string.Join("   •   ",new[]{"PhoneNumber","email"}.Select(k=>row[k].ToString()).Where(x=>x!="")));
            Line(string.Join("  ",new[]{"Address","City","State","ZipCode","Community"}.Select(k=>row[k].ToString()).Where(x=>x!="")));
            string Consent(string key)=>row[key] is true?"Yes":"No";
            Line("Phone messages   "+Consent("PhoneMessages")+"     Email   "+Consent("ReceiveEmail")+"     Mail   "+Consent("ReceiveMail"));
            int matches=row.IsNull("DOB")?0:await Task.Run(()=>store.RegistrationMatches(row["FirstName"].ToString(),row["LastName"].ToString(),(DateTime)row["DOB"]));
            var candidate=PatronAccount.Candidate(row);
            bool clear=matches==1 && candidate!=null;
            string directoryStatus=matches!=1?"Possible duplicate or missing birth date.":candidate==null?"The proposed username needs individual review.":"Practice account";
            if(clear && !store.IsPractice){
                try{
                    clear=!await Task.Run(()=>PatronAccount.Conflict(row));
                    directoryStatus=clear?"No matching local registration or directory account.":"Potential duplicate. Review Account search before proceeding.";
                }catch{clear=false;directoryStatus="Directory unavailable. You can still record verification.";}
            }
            Line("Windows account   "+(candidate??"Review required"),true);
            if(!clear)Line(directoryStatus);
            Line("CTC staff member or initials",true);
            var staff=new TextBox{MaxLength=50,Text=row["CTCStaff"].ToString(),Padding=new Thickness(6)};
            body.Children.Add(staff);
            Line("Type of ID presented",true);
            var type=new ComboBox{ItemsSource=Store.IdTypes,SelectedItem=row["TypeofID"].ToString(),Padding=new Thickness(6)};
            body.Children.Add(type);
            var verified=new CheckBox{Content="I reviewed the patron’s identity and the information above.",Foreground=Foreground,Margin=new Thickness(0,15,0,10)};
            body.Children.Add(verified);
            var secret=new PasswordBox{MaxLength=128,Padding=new Thickness(6)};
            if(!store.IsPractice && clear){
                Line("Temporary password",true);
                body.Children.Add(secret);
                Line("Must change at first sign-in.");
            }else if(store.IsPractice)Line("Practice only. No directory changes.");
            var note=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,8)};
            body.Children.Add(note);
            bool saving=false,complete=false,cachePending=false;
            var buttons=new WrapPanel();
            async void Save(bool create){
                if(saving || (create && !clear))return;
                if(verified.IsChecked!=true || type.SelectedIndex<0 || string.IsNullOrWhiteSpace(staff.Text)){
                    note.Text="Enter initials, select an ID type and confirm the review.";return;
                }
                using var password=secret.SecurePassword;
                if(create && !store.IsPractice && password.Length==0){note.Text="Enter a temporary password.";return;}
                string initials=staff.Text.Trim(),kind=type.Text;
                if(create && !store.IsPractice && MessageBox.Show(dlg,"Create and enable "+candidate+" for registration #"+id+"? Verify that the patron does not have an existing account.",
                    "Confirm new Windows account",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
                saving=true;body.IsEnabled=false;note.Text="Saving…";
                try{
                    await Task.Run(()=>store.VerifySubmission(row,initials,kind,create?password:null));
                    complete=create;
                    if(create && !store.IsPractice){
                        try{await Task.Run(()=>store.EnsureSnapshot(id));}
                        catch{cachePending=true;}
                    }
                    saving=false;dlg.DialogResult=true;
                }catch(ArgumentException e){note.Text=e.Message;}
                catch{
                    note.Text=create?"Creation could not be confirmed. A disabled or active account may exist. Check Account search and Intake before any retry. Ask an administrator to reconcile any mismatch.":"Save could not be confirmed. Close and refresh before retrying.";
                    foreach(Button button in buttons.Children)if(!button.IsCancel)button.IsEnabled=false;
                }finally{secret.Clear();saving=false;body.IsEnabled=true;}
            }
            var submit=Primary(store.IsPractice?"Simulate processing":"Create account",()=>Save(true));
            submit.IsEnabled=clear;
            if(!store.IsPractice)buttons.Children.Add(ActionButton("Save verification only",()=>Save(false)));
            var cancel=ActionButton("Cancel",dlg.Close);cancel.IsCancel=true;buttons.Children.Add(cancel);
            if(clear)buttons.Children.Add(submit);
            buttons.HorizontalAlignment=HorizontalAlignment.Right;
            body.Children.Add(buttons);
            dlg.Closing+=(_,e)=>e.Cancel=saving;
            if(dlg.ShowDialog()==true){
                refreshing=true;busy=false;
                Load(complete?Page.Patrons:Page.Intake,"",false,complete?"Created "+candidate+(cachePending?" • Use Repair account list. Do not recreate.   ":" • Check Account overview for first sign-in and printing.   "):"Verification saved • Account pending.   ");
            }
        }catch{Status.Text="Cannot load intake. Check the connection and refresh.";}
        finally{if(!refreshing)busy=false;}
    }
}
