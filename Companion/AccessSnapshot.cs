using System;
using System.Data.OleDb;
using System.IO;
using System.Security.Cryptography;

namespace Companion;

sealed partial class Store
{
    // Access account search uses a local cache, separate from the linked registration.
    internal bool EnsureSnapshot(int id)
    {
        if(IsPractice)throw new InvalidOperationException();
        LabPolicy.Require();
        var row=Submission(id);
        string login=row["UserName"].ToString();
        if(row["IntakeStatus"].ToString()!="Account Created" || !PatronAccount.Valid(login))
            throw new InvalidOperationException("Not a completed account.");
        var account=PatronAccount.Lookup(login);
        if(account==null || !account.Matches(row) || !string.Equals(account.Staff,row["CTCStaff"].ToString(),StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(account.CommonName,login,StringComparison.OrdinalIgnoreCase) || account.Description!="Created by Cyber Center Companion")
            throw new InvalidOperationException("Account identity mismatch.");
        using var reservation=ReserveSubmission();
        const string backup=@"\\files.example.invalid\Example\CyberCenterBackups\example-backup\VolunteerBeforeSnapshot.accdb";
        using(var src=File.OpenRead(backup))
            if(Convert.ToHexString(SHA256.HashData(src))!="REPLACE_WITH_VERIFIED_SHA256")
                throw new InvalidOperationException("Check client backup.");
        dynamic engine=Activator.CreateInstance(Type.GetTypeFromProgID("DAO.DBEngine.120",true));
        dynamic db=engine.OpenDatabase(Volunteer,false,true);
        try{
            if(!string.IsNullOrEmpty((string)db.TableDefs["ADData"].Connect))throw new InvalidOperationException("Unexpected snapshot target.");
        }finally{db.Close();}
        using var c=new OleDbConnection(new OleDbConnectionStringBuilder{
            Provider="Microsoft.ACE.OLEDB.12.0",DataSource=Volunteer,["Mode"]="ReadWrite",["OLE DB Services"]=-2
        }.ConnectionString);
        c.Open();
        using var tx=c.BeginTransaction();
        int Count(){
            using var cmd=new OleDbCommand("SELECT Count(*) FROM ADData WHERE UserID=?",c,tx);
            cmd.Parameters.AddWithValue("user",login);
            return (int)cmd.ExecuteScalar();
        }
        int count=Count();
        if(count==1){tx.Rollback();return false;}
        if(count!=0)throw new InvalidOperationException("Duplicate cache records.");
        using var insert=new OleDbCommand(@"INSERT INTO ADData
            ([FirstName],[FirstNameLegal],[LastName],[UserID],[AccountStatus],[CommonName],[DisplayName],[NameAD],
             [Created],[Description],[DistinguishedName],[LastLogon],[logonCount],[Birthday],[Volunteer])
            VALUES (?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)",c,tx);
        void Add(string value)=>insert.Parameters.Add("p"+insert.Parameters.Count,OleDbType.VarWChar,255).Value=string.IsNullOrEmpty(value)?DBNull.Value:value;
        Add(account.Given);Add(account.Legal);Add(account.Last);Add(account.User);Add(account.Flags.ToString());
        Add(account.CommonName);Add(account.Display);Add(account.CommonName);
        insert.Parameters.Add("created",OleDbType.Date).Value=account.Created;
        Add(account.Description);Add(account.Distinguished);
        insert.Parameters.Add("lastLogin",OleDbType.Date).Value=(object)account.LastLogon??DBNull.Value;
        insert.Parameters.Add("logons",OleDbType.Integer).Value=account.Logons;
        Add(account.Birthday);Add(account.Staff);
        if(insert.ExecuteNonQuery()!=1 || Count()!=1)throw new InvalidOperationException("Cannot verify the new snapshot.");
        tx.Commit();
        return true;
    }
}