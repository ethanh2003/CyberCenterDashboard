using System;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace Companion;

internal record PhotoEntry(string Folder,string File,long Length);
internal static class Reconciliation
{
    internal static bool NameOK(string text)=>Regex.IsMatch(text,@"\A[A-Za-z0-9]+\z");
    static string Key(string first,string last)=>first.Trim()+"."+last.Trim();
    internal static DataTable Inspect(DataTable forms,DataTable accounts,PhotoEntry[] photos)
    {
        var report=new DataTable();
        foreach(var heading in new[]{"Source","Record","Finding","Suggestion"})report.Columns.Add(heading);
        void Add(string source,string record,string issue,string suggestion="")=>report.Rows.Add(source,record,issue,suggestion);
        var legal=forms.AsEnumerable().ToLookup(r=>Key(r["FirstName"].ToString(),r["LastName"].ToString()),StringComparer.OrdinalIgnoreCase);
        var preferred=forms.AsEnumerable().ToLookup(r=>Key(r["PreferredFirstName"].ToString(),r["LastName"].ToString()),StringComparer.OrdinalIgnoreCase);
        var names=photos.Where(p=>p.Length>0 && PatronPhotos.Extensions.Contains(Path.GetExtension(p.File),StringComparer.OrdinalIgnoreCase))
            .Select(p=>Path.GetFileNameWithoutExtension(p.File)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach(DataRow row in forms.Rows){
            string id=row["ClientID"].ToString();
            foreach(string field in new[]{"FirstName","LastName"}){
                string text=row[field].ToString();
                if(!NameOK(text))Add("Form",id,(text==""?"Missing ":"Check characters in ")+field);
            }
            if(row.IsNull("DOB"))Add("Form",id,"Missing date of birth");
            if(string.IsNullOrWhiteSpace(row["PreferredFirstName"].ToString()) && NameOK(row["FirstName"].ToString()) && row["IntakeStatus"].ToString()=="Submitted")
                Add("Form",id,"No preferred name","Use legal first name");
        }
        foreach(var group in forms.AsEnumerable().Where(r=>!r.IsNull("DOB")&&!r.IsNull("FirstName")&&!r.IsNull("LastName"))
            .GroupBy(r=>(r["FirstName"].ToString().ToUpperInvariant(),r["LastName"].ToString().ToUpperInvariant(),r["DOB"])).Where(g=>g.Count()>1))
            Add("Duplicate",string.Join(", ",group.Select(r=>r["ClientID"])),"Same legal names and birth date");
        foreach(DataRow account in accounts.Rows){
            string first=account["FirstName"].ToString(),last=account["LastName"].ToString(),user=account["UserID"].ToString();
            string key=Key(first,last);
            if(string.IsNullOrWhiteSpace(first)||string.IsNullOrWhiteSpace(last))Add("Account",user,"Incomplete name");
            if(!user.Equals(key,StringComparison.OrdinalIgnoreCase))Add("Account",user,"Username differs from first.last");
            int count=legal[key].Count();
            if(count==0)count=preferred[key].Count();
            if(count!=1)Add("Account",user,count==0?"No matching form":"Several matching forms");
            if(!names.Contains(user))Add("Account",user,"Missing photo");
        }
        foreach(var photo in photos){
            string[] parts=photo.File.Split('.');
            if(parts.Length!=3 || !NameOK(parts[0]) || !NameOK(parts[1]))Add(photo.Folder,photo.File,"Expected first.last.extension");
            if(!PatronPhotos.Extensions.Contains(Path.GetExtension(photo.File),StringComparer.OrdinalIgnoreCase))Add(photo.Folder,photo.File,"Unsupported file type");
            if(photo.Length==0)Add(photo.Folder,photo.File,"Empty file");
        }
        return report;
    }
}

sealed partial class Store
{
    public (DataTable Report,DataTable Forms,DataTable Accounts) InspectRecords(){
        if(!IsPractice)LabPolicy.Require(true);
        using var c=Open(Page.Patrons);
        var forms=Query(c,"SELECT ClientID, FirstName, LastName, PreferredFirstName, DOB, IntakeStatus, UserName, IntakeDate FROM ClientMainInfo");
        DataTable accounts;PhotoEntry[] files;
        if(IsPractice){
            accounts=Query(c,"SELECT UserName AS UserID, FirstName, LastName FROM ClientMainInfo WHERE UserName Is Not Null");
            files=[new("Practice","sample.invalid",0)];
        }else{
            using var source=new OleDbConnection(new OleDbConnectionStringBuilder{
                Provider="Microsoft.ACE.OLEDB.12.0",DataSource=Volunteer,["Mode"]="Read",["OLE DB Services"]=-2}.ConnectionString);
            source.Open();
            accounts=Query(source,"SELECT UserID,FirstName,LastName,AccountStatus,Created,LastLogon FROM ADData");
            files=new[]{PatronPhotos.Finished,PatronPhotos.Pending}.SelectMany(folder=>
                new DirectoryInfo(folder).EnumerateFiles().Where(x=>!x.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .Select(x=>new PhotoEntry(folder==PatronPhotos.Finished?"Photos":"Pending",x.Name,x.Length))).ToArray();
        }
        return (Reconciliation.Inspect(forms,accounts,files),forms,accounts);
    }
    internal void FillPreferred(DataRow row){
        if(!IsPractice)LabPolicy.Require(true);
        if(!Reconciliation.NameOK(row["FirstName"].ToString()) || row["IntakeStatus"].ToString()!="Submitted" ||
            !string.IsNullOrEmpty(row["PreferredFirstName"].ToString()))throw new InvalidOperationException();
        using var c=Open(Page.Patrons,true);
        using var tx=c.BeginTransaction();
        using var cmd=new OleDbCommand(@"UPDATE ClientMainInfo SET PreferredFirstName=FirstName
            WHERE ClientID=? AND StrComp(FirstName,?,0)=0 AND StrComp(LastName,?,0)=0 AND DOB=? AND IntakeStatus='Submitted'
            AND UserName Is Null AND (PreferredFirstName Is Null OR PreferredFirstName='')",c,tx);
        cmd.Parameters.Add("id",OleDbType.Integer).Value=row["ClientID"];
        cmd.Parameters.AddWithValue("first",row["FirstName"]);
        cmd.Parameters.AddWithValue("last",row["LastName"]);
        cmd.Parameters.Add("dob",OleDbType.Date).Value=row["DOB"];
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException();
        tx.Commit();
    }
}

public partial class Shell
{
    async void Reconcile(){
        if(busy)return;
        busy=true;
        try{
            Status.Text="Checking registrations, account snapshot and photo filenames…";
            var result=await Task.Run(store.InspectRecords);
            var panel=new StackPanel{Margin=new Thickness(18)};
            var dialog=Dialog("Reconciliation",panel);dialog.Width=940;dialog.Height=Math.Min(780,SystemParameters.WorkArea.Height);
            var buttons=new WrapPanel();panel.Children.Add(buttons);
            var note=Line("");panel.Children.Add(note);
            var grid=new DataGrid{Height=440,HeadersVisibility=DataGridHeadersVisibility.Column,SelectionMode=DataGridSelectionMode.Single,
                Background=Background,RowBackground=Background,Foreground=Foreground,IsReadOnly=true,CanUserAddRows=false};
            panel.Children.Add(grid);
            void Display(DataTable table,string filter=""){
                var view=new DataView(table){RowFilter=filter};
                grid.ItemsSource=view;note.Text=view.Count+" rows • Directory data is a saved snapshot. Verify current status with Account search.";
            }
            foreach(string group in new[]{"All findings","Form","Duplicate","Account","Photos","Pending"}){
                buttons.Children.Add(ActionButton(group,()=>Display(result.Report,group=="All findings"?"":"[Source]='"+group+"'")));
            }
            buttons.Children.Add(ActionButton("Forms data",()=>Display(result.Forms)));
            buttons.Children.Add(ActionButton("Directory snapshot",()=>Display(result.Accounts)));
            panel.Children.Add(ActionButton("Review suggested change",()=>{
                if(grid.SelectedItem is not DataRowView choice || choice.Row.Table!=result.Report || choice.Row["Suggestion"].ToString()!="Use legal first name"){
                    note.Text="Select a suggested preferred-name correction. Other findings require manual review.";return;
                }
                var form=result.Forms.AsEnumerable().Single(r=>r["ClientID"].ToString()==choice.Row["Record"].ToString());
                if(MessageBox.Show(dialog,"For registration #"+form["ClientID"]+", use "+form["FirstName"]+" as the preferred first name? Verify with the patron first.",
                    "Confirm correction",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
                try{store.FillPreferred(form);form["PreferredFirstName"]=form["FirstName"];result.Report.Rows.Remove(choice.Row);note.Text="Correction saved. Refresh the report to recalculate matches.";}
                catch{note.Text="Save unconfirmed. Refresh the report before retrying.";}
            }));
            Display(result.Report);Status.Text="Reconciliation checks complete.";
            busy=false;dialog.ShowDialog();
        }catch{Status.Text="Cannot complete checks. Verify your administrator role and database and photo-folder access.";}
        finally{busy=false;}
    }
}