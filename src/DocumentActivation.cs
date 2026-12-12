using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Windows;
namespace MDNote {
internal sealed class DocumentActivation:IDisposable {
    internal static MainWindow ActiveWindow;
    readonly string pipeName;readonly Mutex mutex;bool primary;volatile bool stopping;NamedPipeServerStream server;
    static readonly object inboxLock=new object();static readonly System.Collections.Generic.Queue<string[]> inbox=new System.Collections.Generic.Queue<string[]>();static bool inboxClosed;static DocumentActivation current;static Action<string[]> receiver;
    internal static bool StartupPending;
    internal DocumentActivation(string testScope){string identity=Environment.UserDomainName+"\\"+Environment.UserName+"|"+AppDomain.CurrentDomain.BaseDirectory.ToUpperInvariant()+"|"+testScope+"|"+ProcessIntegrityTag();pipeName="MDNote-"+NameHash(identity);bool created=false;try{mutex=new Mutex(true,"Local\\"+pipeName,out created);}catch(UnauthorizedAccessException){mutex=null;}primary=created;}
    static string ProcessIntegrityTag(){
        bool elevated=false;int session=0;
        try{using(var identity=System.Security.Principal.WindowsIdentity.GetCurrent())elevated=new System.Security.Principal.WindowsPrincipal(identity).IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);}catch(Exception){}
        try{using(var self=System.Diagnostics.Process.GetCurrentProcess())session=self.SessionId;}catch(Exception){}
        return (elevated?"elevated":"standard")+"|session"+session.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }
    static string NameHash(string identity){
        ulong a=14695981039346656037UL,b=0x9E3779B97F4A7C15UL;
        unchecked{
            foreach(byte x in Encoding.UTF8.GetBytes(identity)){a^=x;a*=1099511628211UL;b^=(ulong)(x+0x5B);b*=0x100000001B3UL*31UL+2UL;}
            a^=a>>33;a*=0xFF51AFD7ED558CCDUL;a^=a>>33;a*=0xC4CEB9FE1A85EC53UL;a^=a>>33;
            b^=b>>33;b*=0xFF51AFD7ED558CCDUL;b^=b>>33;b*=0xC4CEB9FE1A85EC53UL;b^=b>>33;
        }
        return a.ToString("X16")+b.ToString("X16");
    }
    internal bool Forward(string[] files){var paths=new System.Collections.Generic.List<string>();if(files!=null)foreach(string file in files){try{paths.Add(Path.GetFullPath(file));}catch(PathTooLongException){}catch(IOException){}catch(ArgumentException){}catch(NotSupportedException){}catch(System.Security.SecurityException){}}if(files!=null&&files.Length>0&&paths.Count==0)return true;try{using(var pipe=new NamedPipeClientStream(".",pipeName,PipeDirection.InOut,PipeOptions.Asynchronous)){pipe.Connect(300);using(var writer=new BinaryWriter(pipe,Encoding.UTF8,true)){writer.Write(paths.Count);foreach(string path in paths)writer.Write(path);writer.Flush();}var ack=new byte[1];IAsyncResult pending=pipe.BeginRead(ack,0,1,null,null);if(!pending.AsyncWaitHandle.WaitOne(1000))return true;return pipe.EndRead(pending)==1&&ack[0]==1;}}catch(IOException){return false;}catch(TimeoutException){return false;}catch(UnauthorizedAccessException){return false;}}
    internal static System.Collections.Generic.List<string[]> CloseInbox(){lock(inboxLock){inboxClosed=true;var queued=new System.Collections.Generic.List<string[]>(inbox);inbox.Clear();return queued;}}
    internal static void ReopenInbox(){lock(inboxLock){var owner=current;if(owner!=null&&!owner.stopping)inboxClosed=false;}}
    internal static void DispatchQueued(Application app,string[] batch){var deliver=receiver;if(deliver!=null)deliver(batch);else if(app!=null)DispatchFiles(app,batch);}
    static void DrainInbox(Action<string[]> received){while(true){string[] batch;lock(inboxLock){if(inbox.Count==0)return;batch=inbox.Dequeue();}received(batch);}}
    bool TryQueue(string[] batch){lock(inboxLock){if(stopping||inboxClosed)return false;inbox.Enqueue(batch);return true;}}
    internal void Listen(Application app,Action<string[]> received){current=this;receiver=received;var thread=new Thread(delegate(){while(!stopping){try{using(var pipe=new NamedPipeServerStream(pipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous)){server=pipe;pipe.WaitForConnection();var files=new System.Collections.Generic.List<string>();using(var reader=new BinaryReader(pipe,Encoding.UTF8,true)){int count=reader.ReadInt32();if(count<0||count>1000)continue;for(int i=0;i<count;i++){string file=reader.ReadString();if(file.Length>32767)throw new IOException("Path too long");files.Add(file);}}bool accepted=TryQueue(files.ToArray());try{pipe.WriteByte(accepted?(byte)1:(byte)0);pipe.Flush();pipe.WaitForPipeDrain();}catch(IOException){}if(accepted)app.Dispatcher.BeginInvoke(new Action(delegate{DrainInbox(received);}));}}catch(IOException){}catch(ObjectDisposedException){if(stopping)return;}catch(System.Threading.ThreadAbortException){return;}catch(Exception){if(stopping)return;Thread.Sleep(200);}}});thread.IsBackground=true;thread.Name="MDNote file activation";thread.Start();}
    bool TryAcquirePrimary(){if(primary)return true;if(mutex==null)return false;try{primary=mutex.WaitOne(0);}catch(AbandonedMutexException){primary=true;}return primary;}
    internal static int Run(string[] args){InstallCrashLog(null);using(var activation=new DocumentActivation("")){if(!activation.primary){MainWindow.AllowSetForegroundWindow(-1);var waited=System.Diagnostics.Stopwatch.StartNew();while(!activation.TryAcquirePrimary()){if(activation.Forward(args))return 0;if(waited.ElapsedMilliseconds>=5000)break;Thread.Sleep(50);}}if(!activation.primary){MessageBox.Show(MainWindow.TranslatedText(MainWindow.SavedLanguage(),"MDNote 창으로 파일을 전달하지 못했습니다. 잠시 후 다시 열어 주세요."),"MDNote");return 1;}var app=new Application();InstallCrashLog(app);/* WPF ignores Closing's Cancel during shutdown, so logoff/restart writes recovery drafts here, before the process ends. */app.SessionEnding+=delegate(object sender,SessionEndingCancelEventArgs e){MainWindow.FlushAllForSessionEnd();};app.Exit+=delegate{CloseInbox();};StartupPending=true;/* Windows may activate the app during shutdown, so activation cannot signal session-end cancellation. */activation.Listen(app,delegate(string[] files){DispatchFiles(app,files);});var window=new MainWindow();MainWindow.PrepareLaunchFiles(args);app.Run(window);return 0;}}
    static int CrashLogInstalled,DispatcherCrashLogInstalled;
    internal static void InstallCrashLog(Application app){
        if(System.Threading.Interlocked.Exchange(ref CrashLogInstalled,1)==0)AppDomain.CurrentDomain.UnhandledException+=delegate(object sender,UnhandledExceptionEventArgs e){AppendCrashLog(e.ExceptionObject as Exception,false);};
        if(app!=null&&System.Threading.Interlocked.Exchange(ref DispatcherCrashLogInstalled,1)==0)app.DispatcherUnhandledException+=delegate(object sender,System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e){AppendCrashLog(e.Exception,true);e.Handled=false;};
    }
    internal static string CrashLogPath{get{return Path.Combine(AppDataPaths.Root,"crash-log.txt");}}
    internal static void AppendCrashLog(Exception error,bool dispatcher){
        try{
            string path=CrashLogPath;string folder=Path.GetDirectoryName(path);if(!String.IsNullOrEmpty(folder))Directory.CreateDirectory(folder);
            var entry=new StringBuilder();
            entry.Append('[').Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",System.Globalization.CultureInfo.InvariantCulture)).Append(dispatcher?"] dispatcher unhandled exception\r\n":"] unhandled exception\r\n");
            entry.Append(error==null?"(no Exception object: FailFast or a fatal runtime error)":error.ToString());
            entry.Append("\r\n\r\n");
            RotateCrashLog(path);
            File.AppendAllText(path,entry.ToString(),new UTF8Encoding(false));
        }catch(Exception){}
    }
    const int CrashLogLimit=1024*1024;
    static void RotateCrashLog(string path){
        try{
            var info=new FileInfo(path);if(!info.Exists||info.Length<CrashLogLimit)return;
            string existing=File.ReadAllText(path,Encoding.UTF8);
            int keep=existing.Length/2;
            int at=existing.IndexOf("\r\n\r\n",keep,StringComparison.Ordinal);
            if(at>=0)keep=at+4;
            File.WriteAllText(path,existing.Substring(Math.Min(keep,existing.Length)),new UTF8Encoding(false));
        }catch(Exception){}
    }
    static readonly System.Collections.Generic.Queue<string[]> deferredDispatch=new System.Collections.Generic.Queue<string[]>();
    static bool flushingDeferred;
    internal static void FlushDeferredDispatch(Application app){
        if(app==null||flushingDeferred||deferredDispatch.Count==0)return;
        if(DispatchBlocked(app))return;
        flushingDeferred=true;
        try{
            while(deferredDispatch.Count>0&&!DispatchBlocked(app)){
                string[] next=deferredDispatch.Dequeue();
                DispatchFiles(app,next);
            }
        }finally{flushingDeferred=false;}
    }
    static bool DispatchBlocked(Application app){return StartupPending||MainWindow.HasOpenDocumentDialog(app);}
    internal static void EndStartupForLastClose(){StartupPending=false;}
#if PROBES
    internal static void WithTestInbox(Action<Func<string[],bool>> test){
        if(!Program.IsSelfTest||current!=null||inbox.Count!=0)throw new InvalidOperationException();
        bool closed=inboxClosed;
        try{
            using(var owner=new DocumentActivation(Guid.NewGuid().ToString("N"))){
                current=owner;inboxClosed=false;
                test(owner.TryQueue);
            }
        }finally{current=null;inbox.Clear();inboxClosed=closed;}
    }
#endif
    internal static void CompleteStartup(Application app){StartupPending=false;FlushDeferredDispatch(app);}
    internal static void DispatchFiles(Application app,string[] files){
        if(DispatchBlocked(app)){deferredDispatch.Enqueue(files??new string[0]);return;}
        if(files==null)files=new string[0];
        if(files.Length==0){var fresh=new MainWindow();fresh.Show();fresh.EnsureVisibleForeground();return;}
        MainWindow target=null;
        foreach(string file in files){
            var owner=MainWindow.WindowWithFile(app,file);
            if(owner!=null&&owner.ActivateOpenedFile(file))continue;
            if(target==null||!target.CanTakeForwardedFile){
                target=ActiveWindow;
                if(target==null||!target.CanTakeForwardedFile){
                    target=null;
                    foreach(Window candidate in app.Windows){var editor=candidate as MainWindow;if(editor!=null&&editor.CanTakeForwardedFile){target=editor;break;}}
                }
                if(target==null){target=new MainWindow();target.Show();}
            }
            target.LoadForwardedFile(file);
        }
    }
#if PROBES
    internal static int ActivationTest(string[] args){Program.IsSelfTest=true;string scope=args[1];using(var activation=new DocumentActivation(scope)){if(args[0]=="--activation-client")return activation.Forward(new[]{args[2]})?0:1;if(!activation.primary)return 2;string folder=args[2];bool tabs=args[3]=="tabs";var app=new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};var window=new MainWindow();window.ConfigureActivationTest(tabs);window.LoadFile(Path.Combine(folder,"first.md"));var deadline=new System.Windows.Threading.DispatcherTimer {Interval=TimeSpan.FromSeconds(15)};deadline.Tick+=delegate{File.WriteAllText(Path.Combine(folder,"result.txt"),"ERROR: timeout");app.Shutdown(3);};deadline.Start();activation.Listen(app,delegate(string[] files){DispatchFiles(app,files);app.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.ApplicationIdle,new Action(delegate{int totalTabs=0;foreach(Window item in app.Windows){var editor=item as MainWindow;if(editor!=null)totalTabs+=editor.OpenDocumentCount;}File.WriteAllText(Path.Combine(folder,"result.txt"),"Windows="+app.Windows.Count+"\nTabs="+totalTabs);deadline.Stop();app.Shutdown();}));});window.Loaded+=delegate{File.WriteAllText(Path.Combine(folder,"ready.txt"),"ready");};return app.Run(window);}}
#endif
    public void Dispose(){stopping=true;lock(inboxLock){inboxClosed=true;}var pipe=server;if(pipe!=null)pipe.Dispose();if(mutex==null)return;if(primary)mutex.ReleaseMutex();mutex.Dispose();}
}
}
