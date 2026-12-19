using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.DirectoryServices;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Companion;

sealed partial class Store
{
    static string Escape(string text)=>text.Replace("\\","\\5c").Replace("*","\\2a").Replace("(","\\28").Replace(")","\\29").Replace("\0","\\00");

    internal bool Unlinked(DataRow row){
        string user=row["UserName"].ToString().Trim();
        if(IsPractice)return user=="";
        LabPolicy.Require();
        string first=row["FirstName"].ToString().Trim(),preferred=row["PreferredFirstName"].ToString().Trim(),last=row["LastName"].ToString().Trim();
        if((first=="" && preferred=="") || last=="")return false;
        var names=new[]{first,preferred}.Where(n=>n!="").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var logins=names.Select(n=>n+"."+last).Append(user).Where(x=>x.Length>0).Distinct(StringComparer.OrdinalIgnoreCase);
        var byLogin=string.Concat(logins.Select(x=>"(sAMAccountName="+Escape(x)+")(userPrincipalName="+Escape(x)+"@example.invalid)"));
        var byFirst=string.Concat(names.Select(x=>"(givenName="+Escape(x)+")(physicalDeliveryOfficeName="+Escape(x)+")"));
        using var root=new DirectoryEntry("LDAP://example.invalid/DC=example,DC=invalid",null,null,
            AuthenticationTypes.Secure|AuthenticationTypes.Signing|AuthenticationTypes.Sealing);
        using var query=new DirectorySearcher(root){
            Filter="(&(objectCategory=person)(objectClass=user)(|"+byLogin+"(&(sn="+Escape(last)+")(|"+byFirst+"))))",
            SearchScope=SearchScope.Subtree,ReferralChasing=ReferralChasingOption.None,
            ClientTimeout=TimeSpan.FromSeconds(8),SizeLimit=1
        };
        query.PropertiesToLoad.Add("objectGUID");
        return query.FindOne()==null;
    }

    internal static string Checkpoint(string path,string destination){
        Directory.CreateDirectory(destination);
        string snapshot=Path.Combine(destination,DateTime.UtcNow.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture)+"-"+Guid.NewGuid().ToString("N")+".accdb");
        string Hash(string file){
            using var source=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.ReadWrite);
            return Convert.ToHexString(SHA256.HashData(source));
        }
        string before=Hash(path);
        using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite))
        using(var output=new FileStream(snapshot,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
            input.CopyTo(output);output.Flush(true);
        }
        if(Hash(path)!=before || Hash(snapshot)!=before)throw new IOException("Database changed during backup.");
        File.WriteAllText(snapshot+".sha256",before+"  "+Path.GetFileName(snapshot));
        return snapshot;
    }

    internal void DeleteRegistration(DataRow original,int typedId){
        if(typedId<=0 || typedId!=(int)original["ClientID"])throw new ArgumentException("Confirm the exact ID.");
        using var guard=ReserveSubmission();
        var latest=Submission(typedId);
        if(!original.ItemArray.SequenceEqual(latest.ItemArray))throw new InvalidOperationException("Registration changed.");
        if(!Unlinked(latest))throw new InvalidOperationException("Cannot rule out a Windows account.");
        if(!IsPractice){
            VerifyTarget(Page.Patrons,null);
            Checkpoint(Root+"ExamplePatronsFormData.accdb",@"\\files.example.invalid\Example\CyberCenterBackups\BeforePatronDeletion");
            if(!Unlinked(latest))throw new InvalidOperationException("An account may exist.");
        }
        using var c=Open(Page.Patrons,true);
        using var tx=c.BeginTransaction();
        using var cmd=c.CreateCommand();cmd.Transaction=tx;
        var where=new List<string>();
        foreach(DataColumn col in latest.Table.Columns){
            var name=col.ColumnName;
            if(latest.IsNull(col)){where.Add($"[{name}] Is Null");continue;}
            where.Add(col.DataType==typeof(string)?$"StrComp([{name}],?,0)=0":$"[{name}]=?");
            if(col.DataType==typeof(DateTime))cmd.Parameters.Add(name,OleDbType.Date).Value=latest[col];
            else cmd.Parameters.AddWithValue(name,latest[col]);
        }
        cmd.CommandText="DELETE FROM ClientMainInfo WHERE "+string.Join(" AND ",where);
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("Registration changed.");
        tx.Commit();
    }
}

public partial class Shell
{
    async void RepairSnapshot(){
        if(busy)return;
        if(Selected==null){Status.Text="Select a completed registration.";return;}
        int id=(int)Selected["ClientID"];
        busy=true;
        try{
            bool inserted=await Task.Run(()=>store.EnsureSnapshot(id));
            Status.Text=inserted?"Account list repaired. Refresh any open list.":"The account is already in the list.";
        }catch{Status.Text="Could not confirm a completed Companion account and matching identity. Verify account status. Do not recreate.";}
        finally{busy=false;}
    }
    async void DeleteUnlinked(){
        if(busy)return;
        if(Selected==null){Status.Text="Select one patron to check.";return;}
        int id=(int)Selected["ClientID"];busy=true;
        bool deleted=false,attempted=false;
        try{
            Status.Text="Verifying Windows account status…";
            var record=await Task.Run(()=>store.Submission(id));
            if(!await Task.Run(()=>store.Unlinked(record))){
                Status.Text="Deletion blocked. A Windows account may exist or the identity is incomplete.";return;
            }
            var body=new StackPanel{Margin=new Thickness(24)};
            var dlg=Dialog("Delete patron registration",body);dlg.Height=420;
            body.Children.Add(Line(record["FirstName"]+" "+record["LastName"]+"   •   #"+id,true));
            body.Children.Add(Line("Registered "+record["IntakeDate"]+"   •   "+record["IntakeStatus"]));
            body.Children.Add(Line(store.IsPractice?"Practice record only.":"No matching Windows account found. This permanently deletes the registration from the shared database after a new backup. It does not delete Windows users, photos or logs."));
            body.Children.Add(Line("Type patron ID "+id+" to confirm."));
            var box=new TextBox{Padding=new Thickness(8),MaxLength=12};
            body.Children.Add(box);
            var cancel=ActionButton("Cancel",dlg.Close);cancel.IsCancel=true;body.Children.Add(cancel);
            var remove=ActionButton("Delete registration",()=>dlg.DialogResult=true);
            remove.Background=ColorOf("#AD303C");remove.Foreground=System.Windows.Media.Brushes.White;
            remove.IsEnabled=false;box.TextChanged+=(_,_)=>remove.IsEnabled=box.Text==id.ToString();
            body.Children.Add(remove);
            if(dlg.ShowDialog()!=true){Status.Text="Deletion cancelled.";return;}
            int typed=int.Parse(box.Text);attempted=true;
            Status.Text="Verifying the record and backup…";
            await Task.Run(()=>store.DeleteRegistration(record,typed));
            deleted=true;
        }catch{Status.Text=attempted?"Deletion unconfirmed. Refresh and verify the record and backup before retrying.":"Cannot verify identity or directory access. No deletion attempted.";}
        finally{busy=false;}
        if(deleted)Load(current,"",false,"Registration #"+id+" deleted.   ");
    }
}