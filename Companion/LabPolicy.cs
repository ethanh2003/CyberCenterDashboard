using System;
using System.DirectoryServices;
using System.IO;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Companion;

internal enum Role { None, Volunteer, Administrator }
internal static class LabPolicy
{
    internal static Role Current(){
        try{
            using var identity=WindowsIdentity.GetCurrent();
            if(!identity.IsAuthenticated || identity.User==null)return Role.None;
            using var entry=new DirectoryEntry("LDAP://example.invalid/<SID="+identity.User.Value+">",
                null,null,AuthenticationTypes.Secure|AuthenticationTypes.Signing|AuthenticationTypes.Sealing);
            entry.RefreshCache(["distinguishedName","userAccountControl","objectSid"]);
            if(!identity.User.Equals(new SecurityIdentifier((byte[])entry.Properties["objectSid"].Value,0)) ||
               (Convert.ToInt32(entry.Properties["userAccountControl"].Value)&2)!=0)return Role.None;
            string dn=(string)entry.Properties["distinguishedName"].Value;
            string parent=dn[(dn.IndexOf(',')+1)..].ToUpperInvariant();
            return parent switch {
                "OU=LAB ADMINS,DC=EXAMPLE,DC=INVALID"=>Role.Administrator,
                "OU=LAB VOLUNTEERS,DC=EXAMPLE,DC=INVALID"=>Role.Volunteer,
                _=>Role.None
            };
        }catch{return Role.None;}
    }
    internal static void Require(bool admin=false){
        Role role=Current();
        if(role==Role.None || (admin && role!=Role.Administrator))throw new UnauthorizedAccessException();
    }
}

internal static class FilterProfile
{
    const string Root=@"\\files.example.invalid\CyberCenter\Server Files\script\";
    const string Original="REPLACE_WITH_VERIFIED_SHA256";
    const string JobClub="REPLACE_WITH_VERIFIED_SHA256";
    static string Digest(string path){
        var file=new FileInfo(path);
        if(!file.Exists || file.Length>65536 || file.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException();
        using var stream=file.OpenRead();
        return Convert.ToHexString(SHA256.HashData(stream));
    }
    internal static string Run(string station,int action){
        if(!StationActions.Allowed(station))throw new UnauthorizedAccessException();
        LabPolicy.Require();
        return Apply(@"\\"+station+@"\C$\Windows\System32\drivers\etc\hosts",action);
    }
    internal static string Apply(string path,int action){
        string before=Digest(path);
        if(before!=JobClub && before!=Original)return "Unknown local hosts file. Left unchanged.";
        if(action==4)return before==JobClub?"Job Club filter on":"Standard profile";
        if(action!=5 && action!=6)throw new ArgumentOutOfRangeException();
        string expected=action==5?JobClub:Original;
        if(before==expected)return "Already set.";
        string source=Root+(action==5?"hostsjobclub":"hosts");
        if(Digest(source)!=expected)throw new InvalidDataException();
        string temp=path+".companion-"+Guid.NewGuid().ToString("N");
        string backup=temp+".previous";
        try{
            File.Copy(source,temp,false);
            if(Digest(temp)!=expected || Digest(path)!=before)throw new IOException();
            File.Replace(temp,path,backup);
            if(Digest(backup)!=before || Digest(path)!=expected)
                return "Verify the hosts file and retained .previous copy before continuing.";
            File.Delete(backup);
            return action==5?"Job Club filter applied":"Standard profile restored";
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}