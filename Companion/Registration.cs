using System;
using System.Collections.Generic;
using System.Data;
using System.Data.OleDb;
using System.Linq;
using System.IO;
using System.Net.Mail;
using System.Text.RegularExpressions;

namespace Companion;

sealed record Registration(Dictionary<string,string> Text,DateTime Birth,bool Messages,bool Email,bool Mail);
sealed class DuplicateRegistrationException : ArgumentException
{
    public DuplicateRegistrationException():base("A registration already matches this name and birth date. Review it in the directory."){}
}

sealed partial class Store
{
    public const string Referral="Learned about the center";
    static readonly (string Name,int Size)[] RegistrationColumns=[
        ("FirstName",50),("LastName",50),("PreferredFirstName",255),("email",255),("PhoneNumber",255),
        ("Address",255),("City",255),("State",255),("ZipCode",255),("Community",255),
        ("Ethnicity",50),("Gender",25),("SexualOrientation",25),("HouseholdIncome",30),
        ("HighestEducation",50),(Referral,255)];
    static readonly (string Field,string Source)[] Lists=[
        ("State","State"),("Community","CommunityArea"),("Ethnicity","Ethnicity"),("Gender","Gender"),
        ("SexualOrientation","SexualOrientation"),("HouseholdIncome","IncomeRange"),
        ("HighestEducation","Education"),(Referral,"LearnedAbout")];

    public Dictionary<string,string[]> RegistrationLists()
    {
        if(IsPractice)return Lists.ToDictionary(x=>x.Field,x=>x.Field=="State"?new[]{"IL"}:new[]{"Example","Other"});
        using var c=new OleDbConnection(new OleDbConnectionStringBuilder{
            Provider="Microsoft.ACE.OLEDB.12.0",DataSource=Intake,["Mode"]="Read",["OLE DB Services"]=-2
        }.ConnectionString);
        c.Open();
        var lists=new Dictionary<string,string[]>();
        foreach(var (field,source) in Lists){
            var order=field=="State"?"StateID":"Order";
            var table=Query(c,$"SELECT [{source}Value] FROM [{source}Values] ORDER BY [{order}]");
            lists[field]=table.AsEnumerable().Select(x=>x[0].ToString()).Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct().ToArray();
        }
        if(lists[Referral].Length==0)throw new InvalidOperationException("No referral choices available.");
        return lists;
    }

    public static Dictionary<string,string> ValidateRegistration(Registration form,Dictionary<string,string[]> lists)
    {
        var data=RegistrationColumns.ToDictionary(x=>x.Name,x=>form.Text.GetValueOrDefault(x.Name,"").Trim());
        foreach(var (name,size) in RegistrationColumns)
            if(data[name].Length>size) throw new ArgumentException($"{name} allows up to {size} characters.");
        if(data["PreferredFirstName"]=="")data["PreferredFirstName"]=data["FirstName"];
        foreach(var name in new[]{"FirstName","LastName","PreferredFirstName"})
            if(!Regex.IsMatch(data[name],@"\A[A-Za-z0-9]+\z"))throw new ArgumentException("Enter legal first and last names. The Access form accepts letters and numbers only in names.");
        var today=DateTime.Today;
        DateTime Limit(int years)=>new DateTime(today.Year-years,today.Month,1).AddDays(today.Day-1);
        if(form.Birth.Date>Limit(13)||form.Birth.Date<Limit(120))throw new ArgumentException("Birth date must be between "+Limit(120).ToShortDateString()+" and "+Limit(13).ToShortDateString()+".");
        if(data[Referral]=="")throw new ArgumentException("Select how the patron learned about the center.");
        foreach(var (key,_) in Lists)
            if(data[key]!="" && !lists[key].Contains(data[key]))throw new ArgumentException("Review the current choices for "+key+".");
        var email=data["email"];
        if(email!="" && (!MailAddress.TryCreate(email,out var mail)||mail.Address!=email||!mail.Host.Contains('.')||email.Any(c=>" ,;".Contains(c))))
            throw new ArgumentException("Check the email address.");
        if(data["ZipCode"]!=""&&!Regex.IsMatch(data["ZipCode"],@"^[0-9]{5}$"))throw new ArgumentException("Enter a five-digit ZIP code.");
        if(data["PhoneNumber"]!=""){
            var digits=Regex.Replace(data["PhoneNumber"],@"[() .-]","");
            if(!Regex.IsMatch(digits,@"^[0-9]{10}$"))throw new ArgumentException("Enter a ten-digit phone number.");
            data["PhoneNumber"]=$"({digits[..3]}) {digits[3..6]}-{digits[6..]}";
        }
        return data;
    }

    // Serialize Companion submissions across workstations. Access uses its own locking.
    FileStream ReserveSubmission()
    {
        if(IsPractice)return null;
        try{
            return new FileStream(@"\\files.example.invalid\Example\CyberCenterBackups\CompanionIntake.lock",
                FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose);
        }catch(IOException){
            throw new ArgumentException("Registration is busy or the backup folder is unavailable. Check Intake before submitting again.");
        }
    }

    public int Register(Registration form)
    {
        var data=ValidateRegistration(form,RegistrationLists());
        using var reservation=ReserveSubmission();
        using var c=Open(Page.Patrons,true);
        using var tx=c.BeginTransaction();
        int[] Matches(){
            using var cmd=new OleDbCommand("SELECT ClientID FROM ClientMainInfo WHERE FirstName=? AND LastName=? AND DOB=?",c,tx);
            cmd.Parameters.AddWithValue("first",data["FirstName"]);
            cmd.Parameters.AddWithValue("last",data["LastName"]);
            cmd.Parameters.Add("dob",OleDbType.Date).Value=form.Birth.Date;
            using var r=cmd.ExecuteReader();
            var ids=new List<int>();
            while(r.Read()) ids.Add(r.GetInt32(0));
            return ids.ToArray();
        }
        if(Matches().Length!=0)throw new DuplicateRegistrationException();
        var names=string.Join(",",RegistrationColumns.Select(x=>"["+x.Name+"]"));
        var placeholders=string.Join(",",RegistrationColumns.Select(_=>"?"));
        using var insert=new OleDbCommand($"INSERT INTO ClientMainInfo ({names},DOB,PhoneMessages,ReceiveEmail,ReceiveMail,IntakeDate,IntakeStatus) VALUES ({placeholders},?,?,?,?,Now(),'Submitted')",c,tx);
        foreach(var (field,size) in RegistrationColumns)
            insert.Parameters.Add(field,OleDbType.VarWChar,size).Value=data[field]==""?DBNull.Value:data[field];
        insert.Parameters.Add("birth",OleDbType.Date).Value=form.Birth.Date;
        insert.Parameters.Add("phone",OleDbType.Boolean).Value=form.Messages;
        insert.Parameters.Add("emailOk",OleDbType.Boolean).Value=form.Email;
        insert.Parameters.Add("mailOk",OleDbType.Boolean).Value=form.Mail;
        if(insert.ExecuteNonQuery()!=1)throw new InvalidOperationException("Unexpected insert count.");
        var ids=Matches();
        if(ids.Length!=1)throw new InvalidOperationException("Registration could not be uniquely identified.");
        tx.Commit();
        return ids[0];
    }
}