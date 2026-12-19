using System;
using System.DirectoryServices;
using System.Globalization;
using System.Linq;
using System.Data;
using System.Security;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Companion;

internal sealed record PatronAccount(string User,string Given,string Legal,string Last,string Birthday,bool Enabled,DateTime? LastLogon,Guid Id,bool Standard,int Flags,string Display,string Distinguished,string Staff,string Description,DateTime Created,int Logons,string CommonName,bool? PasswordChangePending)
{
    public const string Base="LDAP://example.invalid/OU=LAB Users,DC=example,DC=invalid";
    internal static string Proposed(string first,string last)
    {
        string name=(first.Trim()+"."+last.Trim()).ToLowerInvariant();
        return Regex.IsMatch(name,@"\A[a-z0-9]+\.[a-z0-9]+\z") && name.Length<=20?name:null;
    }
    internal static bool Valid(string user)=>user!=null && Regex.IsMatch(user,@"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,19}\z");
    public static PatronAccount Lookup(string user)
    {
        if(!Valid(user))throw new ArgumentException("Check the patron username.");
        using var root=new DirectoryEntry(Base,null,null,AuthenticationTypes.Secure|AuthenticationTypes.Signing|AuthenticationTypes.Sealing);
        using var query=new DirectorySearcher(root){
            Filter=$"(&(objectCategory=person)(objectClass=user)(sAMAccountName={user}))",
            SearchScope=SearchScope.OneLevel,SizeLimit=2,ClientTimeout=TimeSpan.FromSeconds(8),
            ReferralChasing=ReferralChasingOption.None
        };
        query.PropertiesToLoad.AddRange(["sAMAccountName","givenName","sn","physicalDeliveryOfficeName","telephoneNumber","userAccountControl","lastLogonTimestamp","objectGUID","primaryGroupID","memberOf","adminCount","displayName","distinguishedName","mail","description","whenCreated","logonCount","cn","pwdLastSet"]);
        using var hits=query.FindAll();
        if(hits.Count==0)return null;
        if(hits.Count!=1)throw new InvalidOperationException("More than one account matched.");
        var props=hits[0].Properties;
        string Read(string key)=>props.Contains(key)?Convert.ToString(props[key][0],CultureInfo.InvariantCulture):"";
        if(!int.TryParse(Read("userAccountControl"),out int flags))throw new InvalidOperationException("Unknown account state.");
        return new(Read("sAMAccountName"),Read("givenName"),Read("physicalDeliveryOfficeName"),Read("sn"),
            Read("telephoneNumber"),(flags&2)==0,long.TryParse(Read("lastLogonTimestamp"),out long time)&&time>0?DateTime.FromFileTime(time):null,new Guid((byte[])props["objectGUID"][0]),
            Read("primaryGroupID")=="513" && !props.Contains("memberOf") && Read("adminCount")!="1" && flags is 512 or 514 or 544 or 546,flags,Read("displayName"),Read("distinguishedName"),Read("mail"),Read("description"),
            ((DateTime)props["whenCreated"][0]).ToLocalTime(),int.TryParse(Read("logonCount"),out var logons)?logons:0,Read("cn"),long.TryParse(Read("pwdLastSet"),out long changed)?changed==0:null);
    }
    public static string Candidate(DataRow row)=>Proposed(row["PreferredFirstName"].ToString(),row["LastName"].ToString());

    public static bool Conflict(DataRow row){
        string login=Candidate(row);
        if(login==null || row["DOB"] is not DateTime birth)return true;
        string legal=row["FirstName"].ToString(),given=row["PreferredFirstName"].ToString(),last=row["LastName"].ToString();
        if(!Regex.IsMatch(legal,@"\A[A-Za-z0-9]{1,50}\z"))return true;
        using var root=new DirectoryEntry(Base,null,null,AuthenticationTypes.Secure|AuthenticationTypes.Signing|AuthenticationTypes.Sealing);
        using var query=new DirectorySearcher(root){
            Filter=$"(&(objectCategory=person)(objectClass=user)(|(sAMAccountName={login})(&(sn={last})(|(physicalDeliveryOfficeName={legal})(givenName={given})(givenName={legal})))))",
            SearchScope=SearchScope.OneLevel,SizeLimit=50,ClientTimeout=TimeSpan.FromSeconds(8),ReferralChasing=ReferralChasingOption.None
        };
        query.PropertiesToLoad.AddRange(["sAMAccountName","telephoneNumber"]);
        using var hits=query.FindAll();
        foreach(SearchResult hit in hits){
            var props=hit.Properties;
            if(!props.Contains("samaccountname") || string.Equals(login,props["samaccountname"][0].ToString(),StringComparison.OrdinalIgnoreCase))return true;
            if(!props.Contains("telephoneNumber") || !DateTime.TryParse(props["telephoneNumber"][0].ToString(),CultureInfo.GetCultureInfo("en-US"),DateTimeStyles.None,out var other) || other.Date==birth.Date)return true;
        }
        return hits.Count>=50;
    }

    // Only a new entry returned by Children.Add can be modified. Never bind to an existing username to change it.
    public static void Create(DataRow row,string staff,SecureString initial){
        if(initial==null || initial.Length==0)throw new ArgumentException("Enter a temporary password.");
        var login=Candidate(row);
        if(login==null || Conflict(row))throw new ArgumentException("Possible matching account. Review the patron directory.");
        using var root=new DirectoryEntry(Base,null,null,AuthenticationTypes.Secure|AuthenticationTypes.Signing|AuthenticationTypes.Sealing);
        using var account=root.Children.Add("CN="+login,"user");
        void Set(string key,object value)=>account.Properties[key].Value=value;
        Set("sAMAccountName",login);
        Set("userPrincipalName",login+"@example.invalid");
        Set("givenName",row["PreferredFirstName"].ToString());
        Set("sn",row["LastName"].ToString());
        Set("displayName",row["PreferredFirstName"]+" "+row["LastName"]);
        Set("physicalDeliveryOfficeName",row["FirstName"].ToString());
        Set("telephoneNumber",((DateTime)row["DOB"]).ToString("M/d/yyyy",CultureInfo.InvariantCulture));
        Set("mail",staff);
        Set("description","Created by Cyber Center Companion");
        Set("userAccountControl",514);
        account.CommitChanges();
        var created=account.Guid;
        if(created==Guid.Empty)throw new InvalidOperationException("Could not verify the new entry.");
        var pointer=Marshal.SecureStringToBSTR(initial);
        try{account.Invoke("SetPassword",new object[]{Marshal.PtrToStringBSTR(pointer)});}
        finally{Marshal.ZeroFreeBSTR(pointer);}
        account.RefreshCache(["primaryGroupID","memberOf","userAccountControl","objectGUID"]);
        if(account.Guid!=created || Convert.ToInt32(account.Properties["primaryGroupID"].Value)!=513 ||
           account.Properties["memberOf"].Count!=0 || Convert.ToInt32(account.Properties["userAccountControl"].Value)!=514)
            throw new InvalidOperationException("Unexpected account defaults. Administrator review required.");
        Set("pwdLastSet",0);
        account.CommitChanges();
        Set("userAccountControl",512);
        account.CommitChanges();
        account.RefreshCache(["userAccountControl","objectGUID"]);
        if(account.Guid!=created || Convert.ToInt32(account.Properties["userAccountControl"].Value)!=512)
            throw new InvalidOperationException("Cannot verify activation.");
    }

    internal void Maintain(DataRow registration,bool? enable,SecureString password){
        var current=Lookup(User);
        if(current==null || current.Id!=Id || !current.Standard || current.Flags!=Flags ||
            !current.Matches(registration) || registration["IntakeStatus"].ToString()!="Account Created" ||
            !User.Equals(registration["UserName"].ToString(),StringComparison.OrdinalIgnoreCase) ||
            !User.Equals(Candidate(registration),StringComparison.OrdinalIgnoreCase) ||
            User.Equals(Environment.UserName,StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Identity or account state changed.");
        using var entry=new DirectoryEntry("LDAP://example.invalid/<GUID="+Id.ToString("N")+">",null,null,
            AuthenticationTypes.Secure|AuthenticationTypes.Signing|AuthenticationTypes.Sealing);
        entry.RefreshCache(["objectGUID","sAMAccountName","userAccountControl","memberOf","adminCount","primaryGroupID","distinguishedName"]);
        if(entry.Guid!=Id || !User.Equals(entry.Properties["sAMAccountName"].Value?.ToString(),StringComparison.OrdinalIgnoreCase)
            || !("CN="+User+",OU=LAB Users,DC=example,DC=invalid").Equals(entry.Properties["distinguishedName"].Value?.ToString(),StringComparison.OrdinalIgnoreCase)
            || entry.Properties["memberOf"].Count!=0 || Convert.ToInt32(entry.Properties["adminCount"].Value)==1
            || Convert.ToInt32(entry.Properties["primaryGroupID"].Value)!=513
            || Convert.ToInt32(entry.Properties["userAccountControl"].Value)!=Flags)
            throw new InvalidOperationException("Account needs administrator review.");
        if(enable.HasValue){
            if(enable.Value==Enabled)throw new InvalidOperationException("No state change.");
            int desired=enable.Value?Flags & ~2:Flags | 2;
            entry.Properties["userAccountControl"].Value=desired;
            entry.CommitChanges();
            entry.RefreshCache(["userAccountControl"]);
            if(Convert.ToInt32(entry.Properties["userAccountControl"].Value)!=desired)
                throw new InvalidOperationException("Status could not be verified.");
        }else{
            if(!Enabled || password==null || password.Length==0)throw new ArgumentException("Check temporary password.");
            var buffer=Marshal.SecureStringToBSTR(password);
            try{entry.Invoke("SetPassword",new object[]{Marshal.PtrToStringBSTR(buffer)});}
            finally{Marshal.ZeroFreeBSTR(buffer);}
            entry.Properties["pwdLastSet"].Value=0;
            entry.CommitChanges();
        }
    }

    public bool Matches(System.Data.DataRow r)=>string.Equals(Last,r["LastName"].ToString(),StringComparison.OrdinalIgnoreCase)
        && string.Equals(Legal,r["FirstName"].ToString(),StringComparison.OrdinalIgnoreCase)
        && string.Equals(Given,r["PreferredFirstName"].ToString(),StringComparison.OrdinalIgnoreCase)
        && DateTime.TryParse(Birthday,CultureInfo.GetCultureInfo("en-US"),DateTimeStyles.None,out var dob)
        && r["DOB"] is DateTime birth && dob.Date==birth.Date;
}