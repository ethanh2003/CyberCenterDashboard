using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Windows;

namespace Companion;

static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if(args.Contains("--check")) return Check();
        Store store=null;
        try {
            store=args.Contains("--practice")?Store.Practice():new Store();
            var app=new Application();
            return app.Run(new Shell(store));
        } catch(Exception e) {
            MessageBox.Show("Unable to start Cyber Center. Check the 64-bit Access provider and settings.\n"+e.GetType().Name);
            return 1;
        } finally { try {store?.Cleanup();} catch(IOException) {} }
    }

    static int Check()
    {
        var log=Path.Combine(Path.GetTempPath(),"CCA-check.txt");
        File.WriteAllText(log,"");
        void Report(string line)=>File.AppendAllText(log,line+Environment.NewLine);
        int errors=0;
        var live=new Store();
        Store demo=null;
        try {
            try { live.Save(Page.Patrons,null,[]); throw new Exception("Live guard missing"); }
            catch(InvalidOperationException){Report("Live guard OK");}
            if(StationActions.Allowed("LAB-03") || StationActions.Allowed("LAB-21") || StationActions.Allowed("files.example.invalid") ||
                StationActions.Allowed(Environment.MachineName) || !StationActions.Execute("DEMO01",120,true).StartsWith("Practice"))
                throw new Exception("Station restriction failed");
            if(PatronAccount.Proposed("Test","Example")!="test.example" || PatronAccount.Proposed("A*","Test")!=null ||
                PatronAccount.Proposed("OverlongRegistration","Example")!=null)throw new Exception("Username rules failed");
            Report("Station exclusions and username checks OK");
            demo=Store.Practice();
            foreach(var s in new[]{demo,live})
            foreach(var p in Enum.GetValues<Page>())
            try {
                s.Read(p,p==Page.Search?"DEMO01":"");
                if(p is Page.Patrons or Page.Issues or Page.Problems or Page.Activity or Page.Workstations) s.Read(p,"x' OR 1=1");
                Report((s.IsPractice?"Practice ":"Live ")+p+" OK");
            } catch(Exception e){ errors++; Report(p+" "+e.Message); }
            var r=demo.Read(Page.Patrons).Rows.Rows[0];
            try { demo.Save(Page.Patrons,r,["","invalid"]); throw new Exception("Validation missing"); }
            catch(ArgumentException){ Report("Validation OK"); }
            demo.Save(Page.Patrons,r,["555-0100","a@example.org"]);
            try { demo.Save(Page.Patrons,r,["555-0199",""]); throw new Exception("Conflict missed"); }
            catch(InvalidOperationException e) when(e.Message.StartsWith("Record changed")) { Report("Conflict OK"); }
            demo.Save(Page.Issues,null,["example01","Tester","Low","Open","O'Brien"]);
            var i=demo.Read(Page.Issues,"O'Brien").Rows.Rows[0];
            demo.Save(Page.Issues,i,["example01","Tester","High","Closed","Completed"]);
            if(demo.Read(Page.Issues,"Completed").Rows.Rows.Count!=1) throw new Exception("Issue missing");
            live.RegistrationLists();
            var registration=new Registration(new(){["FirstName"]="Demo",["LastName"]="Sample",[Store.Referral]="Example"},new DateTime(1990,2,14),false,false,false);
            void Invalid(Registration entry){
                try{demo.Register(entry);throw new Exception("Accepted invalid registration");}catch(ArgumentException){}
            }
            Invalid(registration with {Birth=DateTime.Today.AddYears(-12)});
            Invalid(registration with {Birth=DateTime.Today.AddYears(-121)});
            foreach(var key in new[]{"FirstName","ZipCode","email","PhoneNumber",Store.Referral,"Gender"}){
                var bad=new System.Collections.Generic.Dictionary<string,string>(registration.Text){[key]="!"};
                Invalid(registration with {Text=bad});
            }
            var id=demo.Register(registration);
            if(demo.RegistrationMatches("Demo","Sample",registration.Birth)!=1 || demo.Read(Page.Intake,id.ToString()).Rows.Rows.Count!=1)throw new Exception("Registration lookup failed");
            try{demo.Register(registration);throw new Exception("Duplicate missed");}
            catch(DuplicateRegistrationException){Report("Registration validation, queue and duplicate guard OK");}
            demo.Save(Page.Problems,null,["DEMO01","Tester","Sample problem"]);
            var problem=demo.Read(Page.Problems,"Sample problem").Rows.Rows[0];
            demo.Save(Page.Problems,problem,["Sample notes","Resolved","Tester"]);
            var resolved=demo.Read(Page.Problems,"Sample problem").Rows.Rows[0];
            if(resolved.IsNull("Resolved_Date"))throw new Exception("Missing resolution date");
            demo.Save(Page.Problems,resolved,["Sample notes","Open",""]);
            if(!demo.Read(Page.Problems,"Sample problem").Rows.Rows[0].IsNull("Resolved_Date"))throw new Exception("Reopen failed");
            for(int report=0;report<6;report++)demo.StatisticsTable(report);
            var pending=demo.Submission(id);
            demo.VerifySubmission(pending,"QA","Photo");
            if(demo.Submission(id)["IntakeStatus"].ToString()!="Account Created")throw new Exception("Practice intake failed");
            Report("Intake, problem resolution, reopening and statistics OK");
            if(demo.Read(Page.Issues,"Completed",true).Rows.Rows.Count!=0 ||
               demo.Read(Page.Problems,"Sample problem",true).Rows.Rows.Count!=1)
                throw new Exception("Open dashboard filters failed");
            Report("Dashboard filters passed");
            FeatureChecks.Run(demo,Report);
            Report("Write checks OK");
            var app=new Application();
            var window=new Shell(demo){ShowInTaskbar=false,Opacity=0,ShowActivated=false};
            window.ContentRendered+=async (_,_)=>{
                try { await window.Smoke(); Report("UI smoke OK"); }
                catch(Exception e){errors++;Report(e.ToString());}
                finally {window.Close();}
            };
            app.Run(window);
        } catch(Exception e){errors++;Report(e.ToString());}
        finally {demo?.Cleanup();}
        Report("Errors "+errors);
        return errors;
    }
}