using System;
using AIQuiet;
class EndTests {
 static int ok;
 static void Check(bool f){if(!f)throw new Exception("Test "+(ok+1)+" failed");ok++;}
 static int Main(){
  try {
   CompletionTests();
   PathTests();
   return 0;
  } catch(Exception error) {
   Console.Error.WriteLine("FAIL: "+error);
   return 1;
  }
 }
 static void CompletionTests(){
  var c=new Completion();
  Check(!c.Finished(Phase.Idle,0,true,true,2000));
  Check(!c.Finished(Phase.Idle,0,true,false,2100));
  Check(c.Finished(Phase.Idle,0,true,false,3100));
  c=new Completion();
  Check(!c.Finished(Phase.Starting,0,true,false,0));
  Check(!c.Finished(Phase.Recording,1,true,false,30));
  Check(!c.Finished(Phase.Missing,1,true,false,20000));
  Check(!c.Finished(Phase.Missing,-1,true,false,35000));
  Check(!c.Finished(Phase.Recording,1,true,false,40000));
  Check(!c.Finished(Phase.Ending,1,true,false,41000));
  Check(!c.Finished(Phase.Ending,0,true,false,41500));
  Check(c.Finished(Phase.Ending,0,true,false,41700));
  c=new Completion();
  Check(!c.Finished(Phase.Recording,1,true,false,0));
  Check(!c.Finished(Phase.Idle,0,true,false,1000));
  Check(c.Finished(Phase.Idle,0,true,false,1250));
  c=new Completion();
  Check(!c.Finished(Phase.Recording,0,true,false,0));
  Check(!c.Finished(Phase.Recording,0,true,false,600000));
  Check(!c.Finished(Phase.Missing,0,false,false,601000));
  Check(c.Finished(Phase.Missing,0,false,false,601600));
  // In Hermes a wake-word stream may stay open past the end of dictation.
  c=new Completion(Client.Hermes);
  Check(!c.Finished(Phase.Recording,1,true,false,0));
  Check(!c.Finished(Phase.Recording,0,true,false,15000));
  Check(!c.Finished(Phase.Idle,1,true,false,16000));
  Check(c.Finished(Phase.Idle,1,true,false,16200));
  c=new Completion(Client.Hermes);
  Check(!c.Finished(Phase.Recording,1,true,false,0));
  Check(!c.Finished(Phase.Missing,1,true,false,1000));
  Check(!c.Finished(Phase.Missing,1,true,false,5000));
  Check(!c.Finished(Phase.Ending,1,true,false,5010));
  Check(c.Finished(Phase.Ending,1,true,false,5210));
  c=new Completion(Client.Hermes);
  Check(!c.Finished(Phase.Idle,1,true,true,2500));
  Check(!c.Finished(Phase.Idle,1,true,false,2510));
  Check(!c.Finished(Phase.Idle,1,true,false,3500));
  Check(c.Finished(Phase.Idle,1,true,false,4100));
  c=new Completion(Client.Hermes);
  Check(!c.Finished(Phase.Recording,1,true,false,0));
  Check(!c.Finished(Phase.Missing,1,false,false,1000));
  Check(c.Finished(Phase.Missing,1,false,false,1500));
  Console.WriteLine("End tests passed: "+ok);
 }
 static void PathTests(){
  // Synthetic absolute paths only. No local installation or profile is required.
  int before=ok;
  string profile=@"C:\Users\Тест Жоао [QA]";
  string local=profile+@"\AppData\Local";
  string home=@"E:\Data Folder\Hermes Home";
  string system=@"C:\Program Files";
  string desktop=@"\hermes-agent\apps\desktop\release\win-unpacked\Hermes.exe";
  var defaults=HermesPath.BuildLocations(null,home,profile,local,system);
  Check(defaults.Contains(profile+@"\.hermes"+desktop));
  Check(defaults.Contains(home+desktop));
  Check(defaults.Contains(local+@"\Programs\Hermes\Hermes.exe"));
  Check(defaults.Contains(system+@"\Hermes\Hermes.exe"));
  string chosen=@"F:\New Folder\Hermes.exe";
  var configured=HermesPath.BuildLocations("\""+chosen+"\"",home,profile,local,system);
  Check(configured.Count==1 && configured.Contains(chosen.ToLowerInvariant()));
  Check(HermesPath.BuildLocations(@".\Hermes.exe",home,profile,local,system).Count==0);
  Check(HermesPath.BuildLocations(@"F:\New Folder\electron.exe",home,profile,local,system).Count==0);
  Check(HermesPath.BuildLocations(null,null,null,null,null).Count==0);
  Console.WriteLine("Path tests passed: "+(ok-before));
 }
}
