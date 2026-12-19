using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.Net.Mail;

namespace Companion;

enum Page { Dashboard, Patrons, Workstations, Issues, Problems, Intake, Duplicates, Activity, Search }
record Result(DataTable Rows, string Note);
record Field(string Name, int Size, string[] Choices = null, bool Optional = false);

sealed partial class Store
{
    public const string Root = @"\\files.example.invalid\CyberCenter\Server Files\CyberCenter Administration Database\";
    public const string Volunteer = Root+"ExamplePatronsVolunteerClientV2.1.accdb";
    public const string Intake = Root+"ExamplePatronsIntakeClient.accdb";
    readonly string practice;
    public bool IsPractice => practice != null;
    public Store() {}
    private Store(string path) => practice = path;

    // Practice never opens the volunteer client.
    public static Store Practice()
    {
        var path = Path.Combine(Path.GetTempPath(),"CCA-"+Guid.NewGuid()+".accdb");
        dynamic engine = Activator.CreateInstance(Type.GetTypeFromProgID("DAO.DBEngine.120",true));
        dynamic db = engine.CreateDatabase(path,";LANGID=0x0409;CP=1252;COUNTRY=0",128);
        try {
            PracticeAdmin(db);
            db.Execute("CREATE TABLE ClientMainInfo (ClientID COUNTER PRIMARY KEY, FirstName TEXT(50), LastName TEXT(50), UserName TEXT(100), UserNameDate DATETIME, IntakeStatus TEXT(50), IntakeDate DATETIME, PhoneNumber TEXT(255), email TEXT(255), DOB DATETIME, PreferredFirstName TEXT(255), Address TEXT(255), City TEXT(255), [State] TEXT(255), ZipCode TEXT(255), Community TEXT(255), Ethnicity TEXT(50), Gender TEXT(25), SexualOrientation TEXT(25), HouseholdIncome TEXT(30), HighestEducation TEXT(50), [Learned about the center] TEXT(255), PhoneMessages YESNO, ReceiveEmail YESNO, ReceiveMail YESNO, CTCStaff TEXT(50), TypeofID TEXT(255))");
            db.Execute("CREATE TABLE IssueLog (ID COUNTER PRIMARY KEY, Issue_Date DATETIME, Patron TEXT(255), Reported_By TEXT(255), Severity TEXT(255), [Status] TEXT(255), [Description] MEMO)");
            db.Execute("CREATE TABLE ProblemLog (ID COUNTER PRIMARY KEY, Reported_Date DATETIME, Affected_Resource TEXT(255), Reported_By TEXT(255), [Status] TEXT(255), Problem_Description MEMO, Problem_Resolution MEMO, Resovled_By TEXT(255), Resolved_Date DATETIME)");
            db.Execute("CREATE TABLE WorkstationEvents (ID COUNTER PRIMARY KEY, ComputerName TEXT(100), [Event] TEXT(100), EventTimeStamp DATETIME, UserName TEXT(100), SessionMinutes LONG)");
            db.Execute("INSERT INTO ClientMainInfo (FirstName,LastName,UserName,IntakeStatus,IntakeDate) VALUES ('Alex','Example',Null,'Submitted',Now())");
            db.Execute("UPDATE ClientMainInfo SET DOB=#1990-01-01#, PreferredFirstName=FirstName");
            db.Execute("INSERT INTO IssueLog (Issue_Date,Patron,Reported_By,Severity,[Status],[Description]) VALUES (Now(),'example01','Demo','Normal','Open','Practice request')");
            db.Execute("INSERT INTO WorkstationEvents (ComputerName,[Event],EventTimeStamp,UserName) VALUES ('DEMO01','User logged on',Now(),'example01')");
            db.Execute("INSERT INTO ProblemLog (Reported_Date,Affected_Resource,[Status],Problem_Description) VALUES (Now(),'DEMO01','Open','Practice problem')");
        } finally { db.Close(); }
        return new Store(path);
    }
    public void Cleanup() { if(IsPractice) File.Delete(practice); }

    public static readonly string Config=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"CyberCenterCompanion","Settings");
    static string Backend(Page page)=>page switch {
        Page.Workstations or Page.Activity => "WorkstationMgr",
        Page.Issues or Page.Problems => "ExamplePatronsVolunteerTables",
        _ => "ExamplePatronsFormData"
    };
    public string Route(Page page)
    {
        if(IsPractice)return "Practice";
        var pages=page==Page.Dashboard?new[]{Page.Patrons,Page.Activity,Page.Issues}:page==Page.Search?new[]{Page.Patrons,Page.Activity}:new[]{page};
        int direct=pages.Count(p=>File.Exists(Path.Combine(Config,Backend(p)+".bin")));
        return direct==0?"Connected via volunteer client":direct==pages.Length?"Connected directly":"Connected via direct and linked tables";
    }
    OleDbConnection Open(Page page,bool write=false,string adminTable=null)
    {
        if(write && !IsPractice) VerifyTarget(page,adminTable);
        var b = new OleDbConnectionStringBuilder { Provider="Microsoft.ACE.OLEDB.12.0", DataSource=practice??Volunteer };
        var name=Backend(page);
        var file=Path.Combine(Config,name+".bin");
        if(!write && !IsPractice && File.Exists(file)){
            b.DataSource=Root+name+".accdb";
            var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
            try { b["Jet OLEDB:Database Password"]=Encoding.UTF8.GetString(bytes); }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        b["Mode"]=write?"ReadWrite":"Read";
        b["OLE DB Services"]=-2;
        var c=new OleDbConnection(b.ConnectionString);
        try { c.Open(); return c; } catch { c.Dispose(); throw; }
    }
    static DataTable Query(OleDbConnection c,string sql,params object[] args)
    {
        using var cmd=new OleDbCommand(sql,c);
        foreach(var x in args) cmd.Parameters.AddWithValue("?",x);
        using var reader=cmd.ExecuteReader();
        var table=new DataTable();
        table.Load(reader);
        return table;
    }
    public Result Read(Page page,string term="",bool openOnly=false)
    {
        using var c=Open(page);
        term=term.Trim();
        const string patrons="SELECT ClientID, FirstName, LastName, UserName, IntakeStatus, IntakeDate, PhoneNumber, email FROM ClientMainInfo ";
        const string match="(InStr(1,[FirstName] & ' ' & [LastName],?,1)>0 OR InStr(1,[UserName],?,1)>0 OR CStr([ClientID])=?)";
        const string events="SELECT TOP 200 ComputerName, EventTimeStamp, [Event], UserName, SessionMinutes FROM WorkstationEvents ";
        const string order=" ORDER BY EventTimeStamp DESC, ID DESC";
        const string limit="Up to 150 records • Refine your search for more";
        object[] parts=[term,term,term];
        switch(page)
        {
            case Page.Dashboard: {
                var stats=new DataTable();
                stats.Columns.Add("Measure"); stats.Columns.Add("Total",typeof(int));
                using var machines=Open(Page.Activity);
                using var logs=Open(Page.Issues);
                void Count(OleDbConnection source,string name,string from) => stats.Rows.Add(name,Query(source,"SELECT Count(*) FROM "+from).Rows[0][0]);
                Count(c,"Patrons","ClientMainInfo");
                Count(c,"Submitted","ClientMainInfo WHERE IntakeStatus='Submitted'");
                Count(machines,"Computers recorded","(SELECT DISTINCT ComputerName FROM WorkstationEvents WHERE ComputerName Is Not Null) AS Machines");
                Count(logs,"Open issues","IssueLog WHERE [Status]='Open'");
                Count(logs,"Open problems","ProblemLog WHERE [Status]='Open'");
                return new(stats,"Counts reflect recorded data. Computer availability is unknown.");
            }
            case Page.Patrons:
            case Page.Intake:
                var criteria=page==Page.Intake?"IntakeStatus='Submitted' AND ":"";
                return new(Query(c,patrons+"WHERE "+criteria+(term==""?"1=1":match)+" ORDER BY IntakeDate DESC, ClientID DESC",term==""?[]:parts),"Newest registrations first • Click a column to sort");
            case Page.Workstations:
                return new(Query(c,@"SELECT ComputerName, Max(EventTimeStamp) AS LastEvent,
                    Max(IIf([Event]='User logged on',EventTimeStamp,Null)) AS LastLogin,
                    Max(IIf([Event] In ('Logoff','User logged off','Auto Logoff User'),EventTimeStamp,Null)) AS LastLogout
                    FROM WorkstationEvents WHERE ComputerName Is Not Null "+
                    (term==""?"":" AND InStr(1,ComputerName,?,1)>0 ")+
                    " GROUP BY ComputerName ORDER BY ComputerName",term==""?[]:[term]),"Recorded events only • Double-click a computer for its history");
            case Page.Activity:
                return new(Query(c,events+(term==""?"":"WHERE ComputerName=?")+order,term==""?[]:[term]),"Latest 200 recorded events • Search by exact computer name");
            case Page.Issues:
                return new(Query(c,"SELECT TOP 150 ID, Issue_Date, Patron, Reported_By, Severity, [Status], [Description] FROM IssueLog "+
                    (openOnly?"WHERE [Status]='Open' ":"WHERE 1=1 ")+(term==""?"":"AND InStr(1,Patron & ' ' & [Description] & ' ' & [Status],?,1)>0 ")+
                    "ORDER BY Issue_Date DESC, ID DESC",term==""?[]:[term]),limit);
            case Page.Problems:
                return new(Query(c,"SELECT TOP 150 ID, Reported_Date, Affected_Resource, Reported_By, [Status], Problem_Description, Problem_Resolution, Resovled_By, Resolved_Date FROM ProblemLog "+
                    (openOnly?"WHERE [Status]='Open' ":"WHERE 1=1 ")+(term==""?"":"AND InStr(1,Affected_Resource & ' ' & Problem_Description & ' ' & [Status],?,1)>0 ")+
                    "ORDER BY Reported_Date DESC, ID DESC",term==""?[]:[term]),limit);
            case Page.Duplicates:
                return new(Query(c,@"SELECT FirstName,LastName,Count(*) AS Matches FROM ClientMainInfo
                    WHERE FirstName Is Not Null AND LastName Is Not Null AND DOB Is Not Null
                    GROUP BY FirstName,LastName,DOB HAVING Count(*)>1 ORDER BY LastName"),"Same first name, last name and birth date • Double-click to review in Patrons");
            default: {
                var rows=new DataTable();
                rows.Columns.Add("Type");rows.Columns.Add("Name");rows.Columns.Add("Identifier");
                foreach(DataRow r in Query(c,patrons+"WHERE "+match,parts).Rows)
                    rows.Rows.Add("Patron",r["FirstName"]+" "+r["LastName"],r["ClientID"]);
                using var computers=Open(Page.Workstations);
                foreach(DataRow r in Query(computers,"SELECT DISTINCT ComputerName FROM WorkstationEvents WHERE InStr(1,ComputerName,?,1)>0",term).Rows)
                    rows.Rows.Add("Computer",r[0],r[0]);
                return new(rows,"Double-click a result to open it");
            }
        }
    }

    public int RegistrationMatches(string first,string last,DateTime dob)
    {
        if(string.IsNullOrWhiteSpace(first) || string.IsNullOrWhiteSpace(last) || dob.Date>DateTime.Today)
            throw new ArgumentException("Enter both names and a valid birth date.");
        using var c=Open(Page.Patrons);
        using var q=new OleDbCommand("SELECT Count(*) FROM ClientMainInfo WHERE [FirstName]=? AND [LastName]=? AND [DOB]=?",c);
        q.Parameters.AddWithValue("first",first.Trim());
        q.Parameters.AddWithValue("last",last.Trim());
        q.Parameters.Add("birth",OleDbType.Date).Value=dob.Date;
        return (int)q.ExecuteScalar();
    }

    static void VerifyTarget(Page page,string adminTable)
    {
        string expected=page switch {
            Page.Patrons=>"REPLACE_WITH_VERIFIED_SHA256",
            Page.Problems or Page.Issues=>"REPLACE_WITH_VERIFIED_SHA256",
            _=>throw new InvalidOperationException("This operation is unavailable.")
        };
        var name=Backend(page)+".accdb";
        var path=Path.Combine(@"\\files.example.invalid\Example\CyberCenterBackups\example-backup",name);
        if(!File.Exists(path) || Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)))!=expected)
            throw new InvalidOperationException("Backup missing or changed. Save blocked.");
        dynamic engine=Activator.CreateInstance(Type.GetTypeFromProgID("DAO.DBEngine.120",true));
        dynamic db=engine.OpenDatabase(Volunteer,false,true);
        try {
            string table=page==Page.Patrons?"ClientMainInfo":page==Page.Issues?"IssueLog":"ProblemLog";
            if(adminTable!=null)table=adminTable;
            dynamic link=db.TableDefs[table];
            if(!((string)link.Connect).EndsWith(";DATABASE="+Root+name,StringComparison.OrdinalIgnoreCase)
               || (string)link.SourceTableName!=table)
                throw new InvalidOperationException("Unexpected table link. Save blocked.");
        } finally { db.Close(); }
    }
    public Field[] Fields(Page page,bool create=false) => page switch {
        Page.Problems when create => [new("Affected_Resource",255,Resources()),new("Reported_By",255),new("Problem_Description",4000)],
        Page.Problems => [new("Problem_Resolution",4000,null,true),new("Status",255,["Open","Hold","Working On It","Resolved","Disregard"]),new("Resovled_By",255,null,true)],
        Page.Patrons => [new("PhoneNumber",255,null,true),new("email",255,null,true)],
        Page.Issues => [new("Patron",255),new("Reported_By",255),new("Severity",255,["Normal","High","Low"]),
            new("Status",255,["Open","Pending","Under Review","Awaiting Patron","Closed"]),new("Description",4000)],
        _ => throw new InvalidOperationException("Unsupported workflow.")
    };
    string[] Resources()
    {
        if(IsPractice) return ["DEMO01"];
        using var c=Open(Page.Problems);
        return Query(c,"SELECT Resource_Name FROM AffectedResources WHERE Resource_Name Is Not Null ORDER BY [Order]").AsEnumerable().Select(r=>r[0].ToString()).ToArray();
    }
    public void Save(Page page,DataRow original,string[] values)
    {
        if(page==Page.Patrons && original==null)throw new InvalidOperationException("Use the registration form.");
        if(!IsPractice && !(page==Page.Patrons && original!=null || page==Page.Problems || page==Page.Issues))
            throw new InvalidOperationException("Unsupported operation.");
        var fields=Fields(page,original==null);
        if(values.Length!=fields.Length) throw new ArgumentException("Invalid record.");
        bool closing=page==Page.Problems && original!=null && values[1] is "Resolved" or "Disregard";
        if(closing && (string.IsNullOrWhiteSpace(values[0]) || string.IsNullOrWhiteSpace(values[2])))
            throw new ArgumentException("Enter resolution notes and who resolved the problem.");
        if(page==Page.Problems && original!=null && !closing && !string.IsNullOrWhiteSpace(values[2]))
            throw new ArgumentException("Clear Resolved by before reopening. The resolution date will also be cleared.");
        if(page==Page.Issues && !IsPractice && (original==null || values[0]!=original["Patron"].ToString())){
            if(PatronAccount.Lookup(values[0].Trim())==null)
                throw new ArgumentException("Check the patron username. No matching Windows account was found.");
        }
        if(original!=null && fields.Select((f,i)=>values[i]==original[f.Name].ToString()).All(x=>x))
            throw new ArgumentException("No changes to save.");
        using var c=Open(page,true);
        using var tx=c.BeginTransaction();
        using var cmd=c.CreateCommand();
        cmd.Transaction=tx;
        for(int i=0;i<fields.Length;i++)
        {
            var f=fields[i];
            var v=values[i].Trim();
            if(original!=null && values[i]==original[f.Name].ToString() && !original.IsNull(f.Name)) {
                cmd.Parameters.Add("v"+i,f.Size>255?OleDbType.LongVarWChar:OleDbType.VarWChar,f.Size).Value=original[f.Name];
                continue;
            }
            if((!f.Optional && v=="") || v.Length>f.Size || (f.Choices!=null && !f.Choices.Contains(v)) ||
                (f.Name=="email" && v!="" && (!MailAddress.TryCreate(v,out var mail) || mail.Address!=v || !mail.Host.Contains('.') || v.Any(ch=>" ,;".Contains(ch)))) ||
                (f.Name=="PhoneNumber" && v!="" && (v.Count(char.IsDigit)<7 || v.Any(ch=>!"0123456789 +()-.".Contains(ch)))))
                throw new ArgumentException("Check "+f.Name);
            cmd.Parameters.Add("v"+i,f.Size>255?OleDbType.LongVarWChar:OleDbType.VarWChar,f.Size).Value=v==""?DBNull.Value:v;
        }
        if(original==null && page==Page.Problems)
            cmd.CommandText="INSERT INTO ProblemLog (Affected_Resource,Reported_By,Problem_Description,[Status],Reported_Date) VALUES (?,?,?,'Open',Now())";
        else if(original==null)
            cmd.CommandText="INSERT INTO IssueLog (Patron,Reported_By,Severity,[Status],[Description],Issue_Date) VALUES (?,?,?,?,?,Now())";
        else
        {
            string key=page==Page.Patrons?"ClientID":"ID";
            string table=page==Page.Patrons?"ClientMainInfo":page==Page.Problems?"ProblemLog":"IssueLog";
            var where=new List<string>{"["+key+"]=?"};
            cmd.Parameters.Add("key",OleDbType.Integer).Value=original[key];
            foreach(DataColumn col in original.Table.Columns)
            {
                if(col.ColumnName==key) continue;
                var name=col.ColumnName;
                if(!new[]{"FirstName","LastName","UserName","IntakeStatus","IntakeDate","Issue_Date","Reported_Date","Affected_Resource","Reported_By","Status","Problem_Description","Resolved_Date"}.Concat(fields.Select(f=>f.Name)).Contains(name))
                    throw new InvalidOperationException("Unexpected field.");
                if(original.IsNull(col)) where.Add($"[{name}] Is Null");
                else {
                    where.Add(col.DataType==typeof(string)?$"StrComp([{name}],?,0)=0":$"[{name}]=?");
                    if(col.DataType==typeof(DateTime)) cmd.Parameters.Add("date",OleDbType.Date).Value=original[col];
                    else cmd.Parameters.AddWithValue("?",original[col]);
                }
            }
            string stamp=page!=Page.Problems?"":!closing?", Resolved_Date=Null":
                original.IsNull("Resolved_Date")?", Resolved_Date=Now()":"";
            cmd.CommandText=$"UPDATE {table} SET "+string.Join(",",fields.Select(f=>$"[{f.Name}]=?"))+stamp+" WHERE "+string.Join(" AND ",where);
        }
        if(cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("Record changed or missing. Cancel and refresh before editing.");
        tx.Commit();
    }
}