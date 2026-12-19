using System;
using System.Data;
using System.Data.OleDb;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;

namespace Companion;

internal enum Policy { General, Hosts, Users, OUs, Versions, Buttons }
internal record PolicyTable(string Table,string Field,string Label);

sealed partial class Store
{
    internal static readonly PolicyTable[] Policies=[
        new("LogonScriptSettings","SettingValue","Logon policy"),
        new("LogonScriptExemptHosts","HostName","Exempt hosts"),
        new("LogonScriptExemptUsers","UserName","Exempt users"),
        new("LogonScriptExemptOUs","OUName","Exempt OUs"),
        new("LogonScriptOverrides","UserName","Version overrides"),
        new("ButtonSettings","Button","Management buttons")
    ];
    static void PracticeAdmin(dynamic db){
        foreach(var p in Policies.Skip(1).Take(4))
            db.Execute("CREATE TABLE ["+p.Table+"] (ID COUNTER PRIMARY KEY, ["+p.Field+"] TEXT(255)"+(p.Table=="LogonScriptOverrides"?", ScriptVersion LONG":"")+")");
        db.Execute("CREATE TABLE LogonScriptSettings (ID COUNTER PRIMARY KEY, SettingName TEXT(255), SettingValue TEXT(255), SettingDescription TEXT(255))");
        db.Execute("INSERT INTO LogonScriptSettings (SettingName,SettingValue) VALUES ('LogonScriptsEnabled','Yes')");
        db.Execute("INSERT INTO LogonScriptSettings (SettingName,SettingValue) VALUES ('LogonScriptVersion','1')");
        db.Execute("CREATE TABLE ButtonSettings (ID COUNTER PRIMARY KEY,[Button] TEXT(255),[Shell] TEXT(255))");
        db.Execute("INSERT INTO ButtonSettings ([Button],[Shell]) VALUES ('Sound Off','Practice')");
    }
    internal DataTable ReadPolicy(Policy kind){
        if(!IsPractice)LabPolicy.Require(true);
        var p=Policies[(int)kind];
        string select=kind switch{
            Policy.General=>"SettingName,SettingValue,SettingDescription",
            Policy.Versions=>"UserName,ScriptVersion",
            Policy.Buttons=>"[Button],[Shell]",
            _=>"["+p.Field+"]"
        };
        using var c=Open(Page.Problems);
        return Query(c,$"SELECT ID,{select} FROM [{p.Table}] ORDER BY ID");
    }
    internal void WritePolicy(Policy kind,DataRow row,string value,int version=1,bool remove=false){
        if(!IsPractice)LabPolicy.Require(true);
        var p=Policies[(int)kind];
        if(kind==Policy.Buttons || (kind==Policy.General && (row==null || remove)) || (row==null && remove))
            throw new InvalidOperationException("Unsupported setting.");
        value=value.Trim();
        if(!remove){
            bool ok=kind switch{
                Policy.General=>row["SettingName"].ToString() switch{
                    "LogonScriptVersion"=>value is "1" or "2",
                    "LogonScriptsEnabled"=>value is "Yes" or "No",
                    _=>false},
                Policy.Hosts=>Regex.IsMatch(value,@"\A[A-Za-z0-9][A-Za-z0-9-]{0,14}\z"),
                Policy.OUs=>Regex.IsMatch(value,@"\A[A-Za-z0-9][A-Za-z0-9 _.'-]{0,63}\z"),
                _=>PatronAccount.Valid(value) && version is 1 or 2
            };
            if(!ok)throw new ArgumentException("Invalid setting. Check the name or version.");
        }
        using var c=Open(Page.Problems,true,p.Table);
        using var tx=c.BeginTransaction();
        if(kind!=Policy.General && !remove){
            using var duplicate=new OleDbCommand($"SELECT Count(*) FROM [{p.Table}] WHERE [{p.Field}]=? AND ID<>?",c,tx);
            duplicate.Parameters.AddWithValue("value",value);
            duplicate.Parameters.Add("id",OleDbType.Integer).Value=row==null?-1:row["ID"];
            if((int)duplicate.ExecuteScalar()!=0)throw new ArgumentException("An entry already exists.");
        }
        using var cmd=c.CreateCommand();
        cmd.Transaction=tx;
        bool v=kind==Policy.Versions;
        if(!remove){
            cmd.Parameters.AddWithValue("value",value);
            if(v)cmd.Parameters.Add("version",OleDbType.Integer).Value=version;
        }
        if(row==null)
            cmd.CommandText=$"INSERT INTO [{p.Table}] ([{p.Field}]"+(v?",ScriptVersion) VALUES (?,?)":") VALUES (?)");
        else{
            var before=row[p.Field].ToString();
            string where=$"ID=? AND StrComp([{p.Field}],?,0)=0";
            cmd.Parameters.Add("id",OleDbType.Integer).Value=row["ID"];
            cmd.Parameters.AddWithValue("before",before);
            if(kind==Policy.General){
                where+=" AND SettingName=?";
                cmd.Parameters.AddWithValue("name",row["SettingName"]);
            }
            if(v){
                where+=" AND ScriptVersion=?";
                cmd.Parameters.Add("previous",OleDbType.Integer).Value=row["ScriptVersion"];
            }
            cmd.CommandText=(remove?$"DELETE FROM [{p.Table}]":$"UPDATE [{p.Table}] SET [{p.Field}]=?"+(v?",ScriptVersion=?":""))+" WHERE "+where;
        }
        if(cmd.ExecuteNonQuery()!=1)throw new InvalidOperationException("The setting changed. Reload and review.");
        tx.Commit();
    }
}

public partial class Shell
{
    async void Administration(){
        if(busy)return;
        if(!store.IsPractice && await Task.Run(LabPolicy.Current)!=Role.Administrator){
            Status.Text="Administrator sign-in required. Practice mode includes synthetic policy records.";return;
        }
        var panel=new StackPanel{Margin=new Thickness(18)};
        var dlg=Dialog(store.IsPractice?"Practice • Administration":"Administration",panel);
        dlg.Width=860;dlg.Height=Math.Min(SystemParameters.WorkArea.Height,760);
        var tabs=new WrapPanel();panel.Children.Add(tabs);
        var title=Line("",true);panel.Children.Add(title);
        var grid=new DataGrid{Height=310,IsReadOnly=true,SelectionMode=DataGridSelectionMode.Single,CanUserAddRows=false,HeadersVisibility=DataGridHeadersVisibility.Column,RowBackground=Background,Foreground=Foreground,Background=Background};
        panel.Children.Add(grid);
        var actions=new WrapPanel();panel.Children.Add(actions);
        var note=Line("");panel.Children.Add(note);
        var scope=Policy.General;
        void Reload(Policy kind){
            scope=kind;grid.ItemsSource=null;actions.Children.Clear();note.Text="";
            title.Text=Store.Policies[(int)kind].Label;
            try{
                grid.ItemsSource=store.ReadPolicy(kind).DefaultView;
                if(kind==Policy.Buttons){
                    note.Text="Original button inventory. Companion uses fixed commands. Choose which actions are available on this workstation.";
                    actions.Children.Add(ActionButton("Configure controls",()=>ConfigureControls(dlg)));
                    return;
                }
                if(kind!=Policy.General)actions.Children.Add(ActionButton("Add",()=>Edit(null)));
                actions.Children.Add(ActionButton("Edit selected",()=>{if(grid.SelectedItem is DataRowView r)Edit(r.Row);}));
                if(kind!=Policy.General)actions.Children.Add(ActionButton("Remove selected",()=>{if(grid.SelectedItem is DataRowView r)Apply(r.Row,"",1,true);}));
            }catch{note.Text="Unable to read policy. Check administrator access and database availability.";}
        }
        void Apply(DataRow row,string value,int version,bool remove){
            var p=Store.Policies[(int)scope];
            string change=remove?"Remove "+row[p.Field]:row==null?"Add "+value:row[p.Field]+" → "+value;
            if(scope==Policy.Versions && !remove)change+=" • Version "+version;
            if(MessageBox.Show(dlg,p.Label+"\n"+change+(store.IsPractice?"\nPractice records only.":"\nThis changes the shared lab policy."),"Confirm policy change",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
            try{store.WritePolicy(scope,row,value,version,remove);Reload(scope);}
            catch(ArgumentException e){note.Text=e.Message;}
            catch{note.Text="Update unconfirmed. Reload this tab and review before retrying.";}
        }
        void Edit(DataRow row){
            var p=Store.Policies[(int)scope];var body=new StackPanel{Margin=new Thickness(18)};
            var edit=Dialog(p.Label,body);edit.Owner=dlg;edit.Height=300;
            var input=new TextBox{Text=row?[p.Field].ToString()??"",MaxLength=64,Padding=new Thickness(6)};
            var choices=new ComboBox{ItemsSource=new[]{"1","2"},SelectedIndex=0,Padding=new Thickness(6)};
            if(scope==Policy.General){
                body.Children.Add(Line(row["SettingName"].ToString(),true));
                if(row["SettingName"].ToString()=="LogonScriptsEnabled")choices.ItemsSource=new[]{"Yes","No"};
                choices.SelectedItem=input.Text;body.Children.Add(choices);
            }else{
                body.Children.Add(Line(p.Field));body.Children.Add(input);
                if(scope==Policy.Versions){body.Children.Add(Line("Script version"));choices.SelectedItem=row?["ScriptVersion"].ToString()??"1";body.Children.Add(choices);}
            }
            body.Children.Add(ActionButton("Review",()=>edit.DialogResult=true));body.Children.Add(ActionButton("Cancel",edit.Close));
            if(edit.ShowDialog()==true)Apply(row,scope==Policy.General?choices.Text:input.Text,choices.Text=="2"?2:1,false);
        }
        foreach(Policy k in Enum.GetValues<Policy>())tabs.Children.Add(ActionButton(Store.Policies[(int)k].Label,()=>Reload(k)));
        tabs.Children.Add(ActionButton("Reconciliation",()=>{dlg.Close();Reconcile();}));
        Reload(scope);dlg.ShowDialog();
    }
}