using System;
using AIQuiet;
class EndTests {
 static int ok;
 static void Check(bool f){if(!f)throw new Exception("Test "+(ok+1)+" failed");ok++;}
 [MTAThread] static int Main(){
  try {
   Environment.SetEnvironmentVariable("AIQUIET_HERMES_EXE",null);
   CompletionTests();
   PathTests();
   HermesTests();
   RenderTests();
   FrameTests();
   Check(PanelPress.Inside(281,815,1600,852,32,32));
   Check(!PanelPress.Inside(281,-5,0,0,32,32));
   Check(!PanelPress.Inside(-1,815,1600,852,32,32));
   Check(!PanelPress.Inside(1600,815,1600,852,32,32));
   Check(!PanelPress.Inside(140,106,800,600,0,20));
   Check(!PanelPress.Inside(140,106,800,600,400,400));
   Check(!PanelPress.Inside(34000,106,40000,400,16,16));
   Console.WriteLine("Panel hit tests passed: 7");
   Check(WindowGuard.Allowed(true,true,true,true,15));
   Check(!WindowGuard.Allowed(false,true,true,true,0));
   Check(!WindowGuard.Allowed(true,false,true,true,0));
   Check(!WindowGuard.Allowed(true,true,false,true,0));
   Check(!WindowGuard.Allowed(true,true,true,false,0));
   Check(!WindowGuard.Allowed(true,true,true,true,400));
   Console.WriteLine("Window guard tests passed: 6");
   return 0;
  } catch(Exception error) {
   Console.Error.WriteLine("FAIL: "+error);
   return 1;
  }
 }
 static void FrameTests(){
  int before=ok;
  string sent="";
  bool minimized=false;
  Func<uint,int,bool> send=(msg,value)=>{sent+=msg+"."+value+" ";return true;};
  Check(!PhoenixFrame.Refresh(()=>minimized,send) && sent=="");
  minimized=true;
  Check(PhoenixFrame.Refresh(()=>minimized,send) && sent=="5.0 15.0 5.1 ");
  sent="";
  Check(!PhoenixFrame.Refresh(()=>minimized,(msg,value)=>{send(msg,value);return false;}) && sent=="5.0 ");
  sent="";
  Check(!PhoenixFrame.Refresh(()=>minimized,(msg,value)=>{send(msg,value);return msg!=15;}) && sent=="5.0 15.0 5.1 ");
  sent="";
  Check(!PhoenixFrame.Refresh(()=>minimized,(msg,value)=>{minimized=false;return send(msg,value);}) && sent=="5.0 ");
  Console.WriteLine("Minimized frame tests passed: "+(ok-before));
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
 static void HermesTests(){
  int before=ok;
  string normal=@"X:\Custom\Hermes.exe", other=@"Y:\Elsewhere\Hermes.exe";
  Check(HermesPath.Allowed(normal,null,null));
  Check(!HermesPath.Allowed(@"X:\Other\electron.exe",null,null));
  Check(!HermesPath.Allowed(@"X:\Other\MyHermes.exe",null,null));
  Check(!HermesPath.Allowed(@"\\host\share\Hermes.exe",null,null));
  var allowed=HermesPath.BuildLocations(normal,null,null,null,null);
  Check(HermesPath.Allowed(normal.ToUpperInvariant(),normal,allowed));
  Check(!HermesPath.Allowed(other,normal,allowed));
  Check(!HermesPath.Allowed(normal,"bad",new System.Collections.Generic.HashSet<string>()));
  Check(Dictation.PortableButton("btn portal-composer-mic active","Диктовать"));
  Check(Dictation.PortableButton("portal-composer-mic","Turn off dictation"));
  Check(Dictation.PortableButton("composer-control-size","Voice dictation"));
  Check(Dictation.PortableButton("inline-flex portal-dictation","Остановить диктовку"));
  Check(!Dictation.PortableButton("inline-flex","Stop dictation"));
  Check(!Dictation.PortableButton("portal-composer-mic-options","Dictate"));
  Check(!Dictation.PortableButton("portal-composer-mic","Voice options"));
  Check(!Dictation.PortableButton("button-composer","Диктовать"));
  Check(!Dictation.PortableButton("composer-control-size","Dictate"));
  Check(!Dictation.PortableButton("portal-composer-voice-toggle","Диктовать"));
  Check(HermesAudio.SameImage(normal,normal.ToLowerInvariant()));
  Check(!HermesAudio.SameImage(normal,other));
  Check(!HermesAudio.SameImage(null,null));
  var edge=new CaptureEdge();
  Check(!edge.Began(1)); // A wake-word stream was already open.
  Check(!edge.Began(1));
  Check(!edge.Began(-1));
  Check(!edge.Began(1));
  Check(!edge.Began(0));
  Check(edge.Began(1));
  Check(!edge.Began(1));
  Check(!edge.Began(0));
  Check(!edge.Began(-1));
  Check(!edge.Began(1));
  Check(!edge.Began(0));
  Check(edge.Began(1));
  var take=new Completion(Client.Hermes,true);
  Check(!take.Finished(Phase.Idle,1,true,false,0));
  Check(!take.Finished(Phase.Missing,0,true,false,550));
  Check(!take.Finished(Phase.Missing,1,true,false,800)); // Short gap
  Check(!take.Finished(Phase.Missing,-1,true,false,5000));
  Check(!take.Finished(Phase.Missing,0,true,false,5100));
  Check(take.Finished(Phase.Missing,0,true,false,5700));
  take=new Completion(Client.Hermes,true);
  Check(!take.Finished(Phase.Missing,1,false,false,0)); // Window hidden, audio still alive
  Check(!take.Finished(Phase.Missing,-1,false,false,1000));
  Check(take.Finished(Phase.Missing,-1,false,false,1550));
  string file=System.IO.Path.Combine(System.IO.Path.GetTempPath(),Guid.NewGuid().ToString("N")+".txt");
  try{
   Check(HermesAudio.Load(file)==null);
   HermesAudio.Save(file,normal);
   Check(HermesAudio.Load(file)==normal);
   System.IO.File.WriteAllText(file,@"X:\Custom\electron.exe");
   Check(HermesAudio.Load(file)==null);
   HermesAudio.Save(file,null);
   Check(!System.IO.File.Exists(file));
  }finally{System.IO.File.Delete(file);}
  Console.WriteLine("Hermes compatibility tests passed: "+(ok-before));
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
