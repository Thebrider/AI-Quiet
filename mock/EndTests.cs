using System;
using AIQuiet;
class EndTests {
 static int ok;
 static void Check(bool f){if(!f)throw new Exception("Test "+(ok+1)+" failed");ok++;}
 [MTAThread] static int Main(){
  try {
   CompletionTests();
   PathTests();
   RenderTests();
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
  Check(defaults.Contains(local+@"\hermes"+desktop));
  Check(HermesPath.BuildLocations(system+@"\Hermes Agent.exe",null,null,null,null).Count==1);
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
 sealed class Sink : DiscordOutput.Stream {
  internal bool Silent,Fail;
  internal int Changes;
  internal Sink(string id,bool muted=false):base(id){Silent=muted;}
  internal override bool Muted { get {return Silent;} }
  internal override bool Gone { get {return Disconnected;} }
  internal override void Observe(){}
  internal override void SetMute(bool value){
   if(Fail && value)throw new InvalidOperationException();
   Silent=value; Changes++;
  }
  public override void Dispose(){}
 }
 static void RenderTests(){
  int before=ok;
  var a=new Sink("A");
  var b=new Sink("B",true);
  var c=new Sink("C");
  int rounds=0;
  using(var output=new DiscordOutput(()=> ++rounds==1 ?
   new System.Collections.Generic.List<DiscordOutput.Stream>{a,b} :
   new System.Collections.Generic.List<DiscordOutput.Stream>{new Sink("A"),c})){
   Check(output.Begin() && a.Silent && b.Silent);
   Check(b.Changes==0 && a.Changes==1);
   output.Check();
   Check(c.Silent && c.Changes==1);
   a.Unmuted=true; // Manual unmute, followed by a manual mute.
   Check(output.End());
   Check(a.Silent && a.Changes==1 && b.Silent && b.Changes==0);
   Check(!c.Silent && c.Changes==2);
   Check(output.End() && c.Changes==2);
  }
  var first=new Sink("A");
  var bad=new Sink("B"){Fail=true};
  using(var output=new DiscordOutput(()=>new System.Collections.Generic.List<DiscordOutput.Stream>{first,bad})){
   Check(!output.Begin());
   Check(!first.Silent && first.Changes==2);
  }
  using(var output=new DiscordOutput(()=>new System.Collections.Generic.List<DiscordOutput.Stream>())){
   Check(!output.Begin());
  }
  var disconnected=new Sink("D");
  using(var output=new DiscordOutput(()=>new System.Collections.Generic.List<DiscordOutput.Stream>{disconnected})){
   Check(output.Begin());
   disconnected.Disconnected=true;
   Check(output.End() && disconnected.Changes==1);
  }
  Console.WriteLine("Output tests passed: "+(ok-before));
 }
}
