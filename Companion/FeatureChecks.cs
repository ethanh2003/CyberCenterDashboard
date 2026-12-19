using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Companion;

static class FeatureChecks
{
    internal static void Run(Store demo,Action<string> log){
        if(!demo.IsPractice)throw new InvalidOperationException();
        var start = new DateTime(2026,1,1,23,58,15);
        foreach(var (seconds,duration) in new[]{(120,"2 minutes"),(300,"5 minutes"),(3600,"1 hour")}){
            var warning = StationActions.RestartWarning(seconds,start);
            if(!warning.Contains("signed out in "+duration) || !warning.Contains(start.AddSeconds(seconds).ToString("h:mm:ss tt")) ||
               !warning.Contains("save all your work now")) throw new Exception("Restart warning failed");
        }
        log("Restart warnings OK");
        var newForm=new Registration(new(){["FirstName"]="Delete",["LastName"]="Fixture",[Store.Referral]="Example"},new DateTime(1990,3,2),false,false,false);
        int sampleId=demo.Register(newForm);
        var fixtureRow=demo.Submission(sampleId);
        try{demo.DeleteRegistration(fixtureRow,sampleId+1);throw new Exception("Missing ID confirmation");}catch(ArgumentException){}
        demo.Save(Page.Patrons,demo.Read(Page.Patrons,"Fixture").Rows.Rows[0],["","qa@example.org"]);
        try{demo.DeleteRegistration(fixtureRow,sampleId);throw new Exception("Stale deletion accepted");}catch(InvalidOperationException){}
        demo.DeleteRegistration(demo.Submission(sampleId),sampleId);
        if(demo.RegistrationMatches("Delete","Fixture",newForm.Birth)!=0)throw new Exception("Practice delete failed");
        log("ID confirmation, stale deletion and practice deletion OK");
        var settings=demo.ReadPolicy(Policy.General);
        var original=settings.Rows[0];
        demo.WritePolicy(Policy.General,original,"No");
        if(demo.ReadPolicy(Policy.General).Rows[0]["SettingValue"].ToString()!="No")throw new Exception("Policy readback");
        try{demo.WritePolicy(Policy.General,original,"Yes");throw new Exception("Stale policy accepted");}
        catch(InvalidOperationException){}
        foreach(var section in new[]{Policy.Hosts,Policy.Users,Policy.OUs,Policy.Versions}){
            demo.WritePolicy(section,null,"Example");
            var entry=demo.ReadPolicy(section).Rows[0];
            try{demo.WritePolicy(section,null,"Example");throw new Exception("Duplicate policy accepted");}catch(ArgumentException){}
            demo.WritePolicy(section,entry,"Example2",2);
            entry=demo.ReadPolicy(section).Rows[0];
            if(entry[Store.Policies[(int)section].Field].ToString()!="Example2")throw new Exception("Edit failed");
            demo.WritePolicy(section,entry,"",1,true);
            if(demo.ReadPolicy(section).Rows.Count!=0)throw new Exception("Removal failed");
        }
        if(demo.ReadPolicy(Policy.Buttons).Rows.Count!=1)throw new Exception("Button list missing");
        ControlSettings.Save([2],[],true);
        if(!StationActions.Execute("DEMO01",2,true).Contains("Unavailable"))throw new Exception("Disabled control accepted");
        ControlSettings.Save([],[2],true);
        log("Practice policies, conflicts, exemptions, overrides and management controls OK");
        var audit=demo.InspectRecords();
        if(!audit.Report.AsEnumerable().Any(r=>r["Finding"].ToString()=="Empty file"))throw new Exception("Photo check failed");
        log("Reconciliation and invalid photo detection OK");
        var folder=Directory.CreateTempSubdirectory("CompanionCheck-");
        string sample=Path.Combine(folder.FullName,"demo.user.png");
        string filter=Path.Combine(folder.FullName,"hosts");
        try{
            var encoder=new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[]{10,20,30,255},4)));
            using(var output=File.Create(sample))encoder.Save(output);
            if(PatronPhotos.Files("demo.user",folder.FullName).Length!=1 ||
               PatronPhotos.Files("demo",folder.FullName).Length!=0)throw new Exception("Unexpected identity match");
            try{PatronPhotos.Files("../demo",folder.FullName);throw new Exception("Invalid name accepted");}catch(ArgumentException){}
            File.WriteAllText(filter,"custom");
            FilterProfile.Apply(filter,5);
            if(File.ReadAllText(filter)!="custom")throw new Exception("Unknown profile overwritten");
            log("Exact photo lookup and unknown filter preservation OK");
        }finally{
            File.Delete(sample);File.Delete(filter);folder.Delete();
        }
        var role=LabPolicy.Current();
        if(role!=Role.Administrator){
            try{new Store().ReadPolicy(Policy.General);throw new Exception("Unauthorized read");}catch(UnauthorizedAccessException){}
            try{LabPolicy.Require(true);throw new Exception("Unauthorized policy change");}catch(UnauthorizedAccessException){}
            log("Administrator restriction OK");
        }
    }
}