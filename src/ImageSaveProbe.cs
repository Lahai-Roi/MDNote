using System;
using System.Collections;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace MDNote {
// --image-save-probe <dir>: the two save rules of the staged pictures (user, 2026-11-04). (1) A link
// inside a fenced code block or an inline code span is literal text: its picture is not moved or
// copied and the link stays as written. (2) A staged picture that another open document (another
// tab or window) also links is COPIED into the saved document's folder and stays in the temp
// folder; the document that saves last, with nobody else linking it, moves it. No clipboard, no
// real input: the product's own Save runs through the SaveTargetPicker seam, like DropProbe.
// Each case has its own temp folder (MainWindow.ImageTempFolderOverride) and its own target
// folder under <dir>.
internal static class ImageSaveProbe {
    const BindingFlags Members=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    static readonly StringBuilder Report=new StringBuilder();
    static readonly StringBuilder Failures=new StringBuilder();
    static bool All=true;static int Passes,Fails;static Exception DispatchError;static Stopwatch Clock;static string OutDir;

    static void Check(string name,bool ok,string expected,string actual){
        if(ok)Passes++;else Fails++;
        All&=ok;
        Report.Append(ok?"PASS ":"FAIL ").Append(name);
        if(!ok)Report.Append(" | expected: ").Append(OneLine(expected)).Append(" | actual: ").Append(OneLine(actual));
        Report.Append('\n');
        if(!ok)Failures.Append(name).Append("\n  expected: ").Append(OneLine(expected)).Append("\n  actual:   ").Append(OneLine(actual)).Append('\n');
    }
    static string OneLine(string value){
        if(value==null)return "-";
        string one=value.Replace("\r","\\r").Replace("\n","\\n");
        return one.Length<=240?one:one.Substring(0,237)+"...";
    }
    static string Nl(string value){return value==null?null:value.Replace("\r\n","\n");}
    static void Pump(){
        LongLineBench.Idle();
        Dispatcher.CurrentDispatcher.Invoke(DispatcherPriority.ApplicationIdle,new Action(delegate{}));
    }
    static FieldInfo NeedField(object owner,string name){
        FieldInfo field=owner.GetType().GetField(name,Members);
        if(field==null)throw new MissingMemberException(owner.GetType().Name+" field "+name);
        return field;
    }
    static T Field<T>(object owner,string name){return (T)NeedField(owner,name).GetValue(owner);}
    static void SetField(object owner,string name,object value){NeedField(owner,name).SetValue(owner,value);}
    static object Call(MainWindow window,string name,params object[] args){
        MethodInfo method=typeof(MainWindow).GetMethod(name,Members);
        if(method==null)throw new MissingMemberException("MainWindow method "+name);
        return method.Invoke(window,args);
    }
    static SourceEditor Source(MainWindow window){return Field<SourceEditor>(window,"source");}
    static string Text(MainWindow window){return Source(window).Document.Text;}
    static string ReadDisk(string file){return File.ReadAllText(file,new UTF8Encoding(false));}
    static int FileCount(string folder){return Directory.Exists(folder)?Directory.GetFiles(folder).Length:0;}
    static void ResetFolder(string folder){
        if(Directory.Exists(folder))Directory.Delete(folder,true);
        Directory.CreateDirectory(folder);
    }
    static void WriteImage(string file){
        var encoder=new System.Windows.Media.Imaging.PngBitmapEncoder();
        var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap(10,10,96,96,System.Windows.Media.PixelFormats.Pbgra32);
        var visual=new System.Windows.Media.DrawingVisual();
        using(var context=visual.RenderOpen())context.DrawRectangle(System.Windows.Media.Brushes.SteelBlue,null,new Rect(0,0,10,10));
        bitmap.Render(visual);
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using(var stream=File.Create(file))encoder.Save(stream);
    }
    static bool SameBytes(string left,string right){
        try{
            byte[] one=File.ReadAllBytes(left),two=File.ReadAllBytes(right);
            if(one.Length!=two.Length)return false;
            for(int i=0;i<one.Length;i++)if(one[i]!=two[i])return false;
            return true;
        }catch(Exception){return false;}
    }
    // The link text a paste writes for a picture in the shared temp folder (absolute path), from the
    // product's own helper.
    static string RefOf(string picture){return MarkdownCommands.ImageReference("",picture);}
    static MainWindow NewWindow(){
        MainWindow window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
        window.Show();
        Pump();
        window.SetMode(true);
        Pump();
        return window;
    }
    static void ResetEditor(MainWindow window,string text){
        window.SetText(text);
        Pump();
        if(!Field<bool>(window,"editing")){window.SetMode(true);Pump();}
    }
    static bool SaveWith(MainWindow window,bool saveAs,string pickTarget,out string error){
        error=null;
        Func<string,string> oldPicker=MainWindow.SaveTargetPicker;
        if(pickTarget!=null)MainWindow.SaveTargetPicker=delegate(string name){return pickTarget;};
        try{return (bool)Call(window,"Save",saveAs);}
        catch(TargetInvocationException ex){error=ex.InnerException!=null?ex.InnerException.GetType().Name+": "+ex.InnerException.Message:ex.Message;return false;}
        finally{MainWindow.SaveTargetPicker=oldPicker;Pump();}
    }
    // Every tab is marked clean first, so closing the window never asks about a document.
    static void SafeClose(MainWindow window){
        if(window==null)return;
        try{
            Call(window,"FlushDocumentChanges");
            Call(window,"CaptureTab");
            IList tabs=Field<object>(window,"documents") as IList;
            if(tabs!=null){
                foreach(object tab in tabs){
                    SetField(tab,"Saved",Field<string>(tab,"Text"));
                    SetField(tab,"Dirty",false);
                }
            }
            // "text" is a property (a lazy snapshot of the editor), not a field.
            SetField(window,"saved",(string)typeof(MainWindow).GetProperty("text",Members).GetValue(window,null));SetField(window,"savedTextMode",typeof(MainWindow).GetProperty("PlainText",Members).GetValue(window,null));
            SetField(window,"recoveredDocument",false);
            window.Close();
            Pump();
        }catch(Exception ex){Check("close window",false,"closed",ex.GetType().Name+": "+ex.Message);}
    }

    /* One window, one document: the text is template with {1},{2},... replaced by the absolute link
       of the staged picture number n; moved[n-1] says whether the save must move that picture into
       doc\ (relative link) or leave it in the temp folder (link unchanged). */
    static void RunCase(string name,string template,bool[] moved){
        MainWindow window=null;
        try{
            string caseDir=Path.Combine(OutDir,name);
            string tempDir=Path.Combine(Path.Combine(OutDir,"temp-images"),name);
            ResetFolder(caseDir);ResetFolder(tempDir);
            MainWindow.ImageTempFolderOverride=tempDir;
            int count=moved.Length;
            string[] pictures=new string[count],refs=new string[count],names=new string[count];
            string text=template;
            for(int i=0;i<count;i++){
                names[i]="pic-"+name+"-"+(i+1)+".png";
                pictures[i]=Path.Combine(tempDir,names[i]);
                WriteImage(pictures[i]);
                refs[i]=RefOf(pictures[i]);
                text=text.Replace("{"+(i+1)+"}",refs[i]);
            }
            string target=Path.Combine(caseDir,"doc.md"),docFolder=Path.Combine(caseDir,"doc");
            string expectText=template;
            int movedCount=0;
            for(int i=0;i<count;i++){
                if(moved[i]){expectText=expectText.Replace("{"+(i+1)+"}","doc/"+names[i]);movedCount++;}
                else expectText=expectText.Replace("{"+(i+1)+"}",refs[i]);
            }
            window=NewWindow();
            ResetEditor(window,text);
            string error;
            bool saved=SaveWith(window,false,target,out error);
            string after=Text(window);
            Check(name+" save succeeded",saved,"saved=True","saved="+saved+" "+error);
            Check(name+" saved text",Nl(after)==Nl(expectText),expectText,after);
            Check(name+" file on disk holds the same text",File.Exists(target)&&Nl(ReadDisk(target))==Nl(expectText),expectText,File.Exists(target)?ReadDisk(target):"(no file)");
            for(int i=0;i<count;i++){
                bool inTemp=File.Exists(pictures[i]),inDoc=File.Exists(Path.Combine(docFolder,names[i]));
                if(moved[i])Check(name+" picture "+(i+1)+" copied into doc\\ (staged kept for undo)",inTemp&&inDoc,"temp=True doc=True","temp="+inTemp+" doc="+inDoc);
                else Check(name+" picture "+(i+1)+" stays in temp, not in doc\\",inTemp&&!inDoc,"temp=True doc=False","temp="+inTemp+" doc="+inDoc);
            }
            Check(name+" doc\\ holds only the moved pictures",FileCount(docFolder)==movedCount,"files="+movedCount,"files="+FileCount(docFolder));
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{SafeClose(window);}
    }

    /* Case 6: two documents (two tabs of one window, or two windows) link the same staged picture.
       Saving the first COPIES it (the other document still needs the temp file); saving the second,
       when nobody else links it any more, MOVES it. */
    static void RunShared(string name,bool twoWindows){
        MainWindow windowA=null,windowB=null;
        try{
            string dirA=Path.Combine(OutDir,name+"-a"),dirB=Path.Combine(OutDir,name+"-b");
            string tempDir=Path.Combine(Path.Combine(OutDir,"temp-images"),name);
            ResetFolder(dirA);ResetFolder(dirB);ResetFolder(tempDir);
            MainWindow.ImageTempFolderOverride=tempDir;
            string fileName="pic-"+name+".png";
            string picture=Path.Combine(tempDir,fileName);
            WriteImage(picture);
            string reference=RefOf(picture);
            string textA="![a]("+reference+")\n",textB="![b]("+reference+")\n";
            string targetA=Path.Combine(dirA,"docA.md"),targetB=Path.Combine(dirB,"docB.md");
            string folderA=Path.Combine(dirA,"docA"),folderB=Path.Combine(dirB,"docB");
            string relA="![a](docA/"+fileName+")\n",relB="![b](docB/"+fileName+")\n";
            windowA=NewWindow();
            ResetEditor(windowA,textA);
            object tabA=null,tabB=null;
            MainWindow saverB;
            if(twoWindows){
                windowB=NewWindow();
                ResetEditor(windowB,textB);
                saverB=windowB;
            }else{
                IList tabs=Field<object>(windowA,"documents") as IList;
                tabA=tabs[0];
                Call(windowA,"CreateTab");Pump();
                tabB=tabs[tabs.Count-1];
                ResetEditor(windowA,textB);
                Call(windowA,"SwitchTab",new object[]{tabA});Pump();
                saverB=windowA;
            }
            Check(name+" setup: first document shows its text",Nl(Text(windowA))==Nl(textA),textA,Text(windowA));
            string error;
            bool savedA=SaveWith(windowA,false,targetA,out error);
            Check(name+" first save succeeded",savedA,"saved=True","saved="+savedA+" "+error);
            string copyA=Path.Combine(folderA,fileName);
            Check(name+" first save copied the picture (docA\\ has it, temp still has it)",File.Exists(copyA)&&SameBytes(picture,copyA)&&File.Exists(picture),"docA=True temp=True","docA="+File.Exists(copyA)+" temp="+File.Exists(picture));
            Check(name+" first document link is relative",Nl(Text(windowA))==relA,relA,Text(windowA));
            Check(name+" first file on disk holds the relative link",File.Exists(targetA)&&Nl(ReadDisk(targetA))==relA,relA,File.Exists(targetA)?ReadDisk(targetA):"(no file)");
            if(twoWindows){
                Check(name+" second document text unchanged",Nl(Text(windowB))==textB,textB,Text(windowB));
            }else{
                Call(windowA,"SwitchTab",new object[]{tabB});Pump();
                Check(name+" second tab text unchanged",Nl(Text(windowA))==textB,textB,Text(windowA));
            }
            Check(name+" temp picture still there before the second save",File.Exists(picture),"temp=True","temp="+File.Exists(picture));
            bool savedB=SaveWith(saverB,false,targetB,out error);
            Check(name+" second save succeeded",savedB,"saved=True","saved="+savedB+" "+error);
            string movedB=Path.Combine(folderB,fileName);
            Check(name+" second save copied the picture (docB\\ has it, staged kept for undo)",File.Exists(movedB)&&File.Exists(picture),"docB=True temp=True","docB="+File.Exists(movedB)+" temp="+File.Exists(picture));
            Check(name+" second document link is relative",Nl(Text(saverB))==relB,relB,Text(saverB));
            Check(name+" second file on disk holds the relative link",File.Exists(targetB)&&Nl(ReadDisk(targetB))==relB,relB,File.Exists(targetB)?ReadDisk(targetB):"(no file)");
            Check(name+" first copy in docA\\ is untouched",File.Exists(copyA)&&FileCount(folderA)==1,"docA files=1","docA files="+FileCount(folderA));
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{SafeClose(windowB);SafeClose(windowA);}
    }

    // Finding 6: Insert staged image into saved MD -> Save -> Undo still resolves staged file;
    // closed-window .draft and Undo history spare staged files while unreferenced stale files clean up.
    static void RunSaveUndoAndDraft(){
        string name="case8-undo-draft";
        MainWindow window=null;
        string oldTestRoot=RecoveryStore.TestRoot;
        Action<System.Collections.Generic.List<string>> oldRecycle=ImageTempCleanup.RecycleOverride;
        try{
            string dir=Path.Combine(OutDir,name);
            string tempDir=Path.Combine(Path.Combine(OutDir,"temp-images"),name);
            string recDir=Path.Combine(dir,"recovery");
            ResetFolder(dir);ResetFolder(tempDir);ResetFolder(recDir);
            MainWindow.ImageTempFolderOverride=tempDir;
            RecoveryStore.TestRoot=recDir;

            string extPic=Path.Combine(dir,"source.png");
            WriteImage(extPic);
            string docFile=Path.Combine(dir,"memo.md");
            string docFolder=Path.Combine(dir,"memo");
            File.WriteAllText(docFile,"# memo\n\n",new UTF8Encoding(false));

            window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            window.Show();
            Call(window,"LoadFileCore",docFile);
            Pump();
            window.SetMode(true);Pump();

            SourceEditor editor=Source(window);
            editor.Select(editor.Document.TextLength,0);Pump();
            string beforeFailure=editor.Document.Text;
            using(var locked=new FileStream(extPic,FileMode.Open,FileAccess.Read,FileShare.None)){
                Call(window,"InsertImageFilesAtCaret",new object[]{new string[]{extPic,extPic}});
                Pump();
            }
            Check(name+" failed staging cancels batch",editor.Document.Text==beforeFailure,"unchanged",OneLine(editor.Document.Text));
            Call(window,"InsertImageFilesAtCaret",new object[]{new string[]{extPic}});Pump();
            string stagedPic=Path.Combine(tempDir,"source.png");
            string afterInsert=editor.Document.Text;
            Check(name+" insert staged image",File.Exists(stagedPic)&&afterInsert.IndexOf(RefOf(stagedPic),StringComparison.Ordinal)>=0,"staged exists and linked","exists="+File.Exists(stagedPic));

            string error;
            bool saved=SaveWith(window,false,null,out error);
            string copiedPic=Path.Combine(docFolder,"source.png");
            Check(name+" save copied to memo\\ and kept staged",saved&&File.Exists(copiedPic)&&File.Exists(stagedPic),"saved=True doc=True temp=True","saved="+saved+" doc="+File.Exists(copiedPic)+" temp="+File.Exists(stagedPic)+" "+error);

            Call(window,"Undo");Pump();
            Check(name+" undo restores staged link and file resolves",editor.Document.Text==afterInsert&&File.Exists(stagedPic)&&SameBytes(extPic,stagedPic),"staged link + intact file","text='"+OneLine(editor.Document.Text)+"' exists="+File.Exists(stagedPic));

            bool savedAgain=SaveWith(window,false,null,out error);
            Check(name+" re-save after undo reuses memo\\ copy without -2 duplicate",savedAgain&&FileCount(docFolder)==1&&File.Exists(copiedPic),"files=1","saved="+savedAgain+" files="+FileCount(docFolder)+" "+error);

            // Closed-window session/recovery draft protection + >7d stale cleanup.
            string draftPic=Path.Combine(tempDir,"draft-only.png");
            string orphanPic=Path.Combine(tempDir,"orphan.png");
            string htmlPic=Path.Combine(tempDir,"a&b.png");
            WriteImage(htmlPic);
            WriteImage(draftPic);
            WriteImage(orphanPic);
            DateTime stale=DateTime.UtcNow.AddDays(-10);
            foreach(string p in new string[]{stagedPic,draftPic,orphanPic,htmlPic}){
                File.SetCreationTimeUtc(p,stale);
                File.SetLastWriteTimeUtc(p,stale);
            }
            var draftRecord=new RecoveryRecord {Name="closed-session",OriginalPath="",PlainText=false,CodePage=65001,Newline="\n"};
            draftRecord.OriginalPath=Path.Combine(tempDir,"closed.md");
            string html="<img src=\"a&amp;b.png\">";
            Check(name+" relative HTML resolves",MainWindow.TempPicturesUsed(html,tempDir).Contains(htmlPic),"resolved",html);
            bool written=RecoveryStore.WriteSync(RecoveryStore.NewDraftId(),draftRecord,null,"![d]("+RefOf(draftPic)+")\n"+html);

            var recycled=new System.Collections.Generic.List<string>();
            ImageTempCleanup.RecycleOverride=delegate(System.Collections.Generic.List<string> files){recycled.AddRange(files);};
            ImageTempCleanup.RunProbeCleanup(window,tempDir);

            bool sparedUndo=!recycled.Contains(stagedPic);
            bool sparedDraft=!recycled.Contains(draftPic);
            bool sweptOrphan=recycled.Contains(orphanPic);
            Check(name+" cleanup spares undo/draft images and sweeps unreferenced stale image",
                written&&sparedUndo&&sparedDraft&&sweptOrphan&&!recycled.Contains(htmlPic),
                "sparedUndo=True sparedDraft=True sweptOrphan=True",
                "sparedUndo="+sparedUndo+" sparedDraft="+sparedDraft+" sweptOrphan="+sweptOrphan+" count="+recycled.Count);
            recycled.Clear();
            draftRecord.Clean=true;
            written=RecoveryStore.WriteSession(Guid.NewGuid().ToString("N").Substring(0,12),0,0,draftRecord,null,"");
            ImageTempCleanup.RunProbeCleanup(window,tempDir);
            Check(name+" offline clean session stops cleanup",written&&recycled.Count==0,"no recycling","count="+recycled.Count);
            recycled.Clear();
            RecoveryStore.TestRoot=Path.Combine(dir,"invalid");
            Directory.CreateDirectory(RecoveryStore.Root);
            File.WriteAllText(Path.Combine(RecoveryStore.Root,"invalid.draft"),"invalid");
            ImageTempCleanup.RunProbeCleanup(window,tempDir);
            Check(name+" invalid draft stops cleanup",recycled.Count==0,"no recycling","count="+recycled.Count);
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{
            ImageTempCleanup.RecycleOverride=oldRecycle;
            RecoveryStore.TestRoot=oldTestRoot;
            SafeClose(window);
        }
    }

    // Finding 8: failing HTML export leaves an existing destination file completely untouched and cleans temp.
    static void RunFailingHtmlExport(){
        string name="case9-html-export-atomic";
        try{
            string dir=Path.Combine(OutDir,name);
            ResetFolder(dir);
            string htmlPath=Path.Combine(dir,"existing.html");
            byte[] original=new UTF8Encoding(false).GetBytes("<!DOCTYPE html><html><body>original-content</body></html>\r\n");
            File.WriteAllBytes(htmlPath,original);

            bool midWriteThrew=false;
            HtmlExporter.WriteObserver=delegate(string phase){
                if(phase=="writing-temp")throw new IOException("simulated mid-write disk error");
            };
            try{
                HtmlExporter.WriteFile(htmlPath,"<html><body>corrupted-new</body></html>");
            }catch(IOException){
                midWriteThrew=true;
            }finally{
                HtmlExporter.WriteObserver=null;
            }
            byte[] afterMid=File.Exists(htmlPath)?File.ReadAllBytes(htmlPath):new byte[0];
            bool midSame=afterMid.Length==original.Length;
            for(int i=0;midSame&&i<original.Length;i++)if(afterMid[i]!=original[i])midSame=false;
            int tmpAfterMid=Directory.GetFiles(dir,"*.tmp").Length;
            Check(name+" mid-write failure keeps original file intact and cleans temp",
                midWriteThrew&&midSame&&tmpAfterMid==0,
                "threw=True same=True tmp=0",
                "threw="+midWriteThrew+" same="+midSame+" tmp="+tmpAfterMid);

            bool lockThrew=false;
            using(var locker=new FileStream(htmlPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                try{HtmlExporter.WriteFile(htmlPath,"<html><body>should-not-replace</body></html>");}
                catch(IOException){lockThrew=true;}
                catch(UnauthorizedAccessException){lockThrew=true;}
            }
            byte[] afterLock=File.Exists(htmlPath)?File.ReadAllBytes(htmlPath):new byte[0];
            bool lockSame=afterLock.Length==original.Length;
            for(int i=0;lockSame&&i<original.Length;i++)if(afterLock[i]!=original[i])lockSame=false;
            int tmpAfterLock=Directory.GetFiles(dir,"*.tmp").Length;
            Check(name+" replace failure keeps original file intact and cleans temp",
                lockThrew&&lockSame&&tmpAfterLock==0,
                "threw=True same=True tmp=0",
                "threw="+lockThrew+" same="+lockSame+" tmp="+tmpAfterLock);
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{HtmlExporter.WriteObserver=null;}
    }

    /* Case 7: the shared picture is copied by a Save As that is then refused (the target is open in
       another window, which also links the picture). The refused save must leave no copy behind, the
       temp picture and every link as they were. */
    static void RunFailedShared(){
        string name="case7";
        MainWindow holder=null,saver=null;
        try{
            string dir=Path.Combine(OutDir,name);
            string tempDir=Path.Combine(Path.Combine(OutDir,"temp-images"),name);
            ResetFolder(dir);ResetFolder(tempDir);
            MainWindow.ImageTempFolderOverride=tempDir;
            string fileName="pic-"+name+".png";
            string picture=Path.Combine(tempDir,fileName);
            WriteImage(picture);
            string reference=RefOf(picture);
            string heldDoc=Path.Combine(dir,"held.md");
            File.WriteAllText(heldDoc,"other\n",new UTF8Encoding(false));
            holder=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
            holder.Show();
            Call(holder,"LoadFileCore",heldDoc);
            Pump();
            holder.SetMode(true);Pump();
            string holderText="![h]("+reference+")\n";
            ResetEditor(holder,holderText);
            saver=NewWindow();
            string saverText="![s]("+reference+")\n";
            ResetEditor(saver,saverText);
            string notice=null;
            Action<string> oldNotice=MainWindow.SaveTargetInUseNotice;
            MainWindow.SaveTargetInUseNotice=delegate(string message){notice=message;};
            bool saved;string error;
            try{saved=SaveWith(saver,true,heldDoc,out error);}finally{MainWindow.SaveTargetInUseNotice=oldNotice;}
            string heldFolder=Path.Combine(dir,"held");
            Check(name+" save refused (the target is open elsewhere)",!saved&&notice!=null,"saved=False, notice set","saved="+saved+", notice="+(notice==null?"(none)":"set")+" "+error);
            Check(name+" no copy left in held\\",FileCount(heldFolder)==0,"files=0","files="+FileCount(heldFolder));
            Check(name+" temp picture still there",File.Exists(picture),"temp=True","temp="+File.Exists(picture));
            Check(name+" saving document's link restored",Nl(Text(saver))==saverText,saverText,Text(saver));
            Check(name+" other document text unchanged",Nl(Text(holder))==holderText,holderText,Text(holder));
            Check(name+" the open file on disk is untouched",Nl(ReadDisk(heldDoc))=="other\n","other\\n",ReadDisk(heldDoc));
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{SafeClose(saver);SafeClose(holder);}
    }

    static void MakeStale(params string[] files){
        DateTime stale=DateTime.UtcNow.AddDays(-10);
        foreach(string file in files){File.SetCreationTimeUtc(file,stale);File.SetLastWriteTimeUtc(file,stale);}
    }
    static System.Collections.Generic.List<string> Swept(MainWindow window,string folder){
        var recycled=new System.Collections.Generic.List<string>();
        var oldRecycle=ImageTempCleanup.RecycleOverride;
        ImageTempCleanup.RecycleOverride=delegate(System.Collections.Generic.List<string> files){recycled.AddRange(files);};
        try{ImageTempCleanup.RunProbeCleanup(window,folder);}finally{ImageTempCleanup.RecycleOverride=oldRecycle;}
        return recycled;
    }
    static RecoveryRecord ReadDraft(string id){
        string[] files=Directory.GetFiles(RecoveryStore.Root,"*-"+id+".draft");
        return files.Length==1?RecoveryStore.Read(files[0]):null;
    }
    static MainWindow OpenWindow(string file){
        MainWindow window=new MainWindow {ShowInTaskbar=false,ShowActivated=false,Width=900,Height=700};
        window.Show();
        Call(window,"LoadFileCore",file);Pump();
        window.SetMode(true);Pump();
        return window;
    }
    static string FirstPicture(string text,string folder){
        string opener=text.IndexOf("![a](",StringComparison.Ordinal)>=0?"![a](":"<img src=\"";
        int from=text.IndexOf(opener,StringComparison.Ordinal);
        if(from<0)return null;
        from+=opener.Length;
        int to=text.IndexOf(opener[0]=='!'?')':'"',from);
        return to<0?null:Path.GetFullPath(Path.Combine(folder,Uri.UnescapeDataString(text.Substring(from,to-from))));
    }

    // Case 10: a document whose picture folder would be the staging folder itself (MDNote\images.md).
    static void RunPictureFolderClash(string kind){
        string name="case10-"+kind,oldRoot=RecoveryStore.TestRoot;
        MainWindow window=null,later=null;
        try{
            string dir=Path.Combine(OutDir,name),staging=Path.Combine(dir,"images"),recovery=Path.Combine(dir,"recovery");
            ResetFolder(dir);Directory.CreateDirectory(staging);Directory.CreateDirectory(recovery);
            MainWindow.ImageTempFolderOverride=staging;RecoveryStore.TestRoot=recovery;
            string picture=Path.Combine(staging,"pasted.png"),target=Path.Combine(dir,kind=="export"?"images.html":"images.md"),error;
            WriteImage(picture);
            if(kind=="earlier"){
                File.WriteAllText(target,"![a](images/pasted.png)\n",new UTF8Encoding(false));
                window=OpenWindow(target);
                Source(window).Document.Insert(0,"edited ");Pump();
                SaveWith(window,false,null,out error);
            }else{
                window=NewWindow();
                ResetEditor(window,"![a]("+RefOf(picture)+")\n");
                SaveWith(window,false,target,out error);
            }
            string linked=File.Exists(target)?FirstPicture(ReadDisk(target),dir):null;
            SafeClose(window);window=null;
            MakeStale(picture);
            later=NewWindow();
            var recycled=Swept(later,staging);
            Check(name+" the picture of the closed document survives the sweep",linked!=null&&File.Exists(linked)&&!recycled.Contains(linked)&&recycled.Contains(picture),
                "linked picture outside the staging folder, staged picture swept","linked="+linked+" swept="+String.Join(";",recycled.ToArray())+" "+error);
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{SafeClose(window);SafeClose(later);RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=oldRoot;}
    }

    // Case 11: Save As carries the pictures of the old document folder for <img> as it does for ![ ]( ).
    static void RunPictureTagSaveAs(){
        string name="case11-tag-save-as";
        MainWindow window=null;
        try{
            string dir=Path.Combine(OutDir,name),from=Path.Combine(dir,"from"),to=Path.Combine(dir,"to"),staging=Path.Combine(dir,"staging");
            ResetFolder(dir);Directory.CreateDirectory(Path.Combine(from,"doc"));Directory.CreateDirectory(to);Directory.CreateDirectory(staging);
            MainWindow.ImageTempFolderOverride=staging;
            string origin=Path.Combine(from,"doc.md"),moved=Path.Combine(to,"doc.md"),error;
            const string text="<img src=\"doc/p.png\" width=\"40\">\n";
            WriteImage(Path.Combine(from,"doc","p.png"));
            File.WriteAllText(origin,text,new UTF8Encoding(false));
            window=OpenWindow(origin);
            bool saved=SaveWith(window,true,moved,out error);
            bool copied=File.Exists(Path.Combine(to,"doc","p.png"));
            Check(name+" the picture follows the document",saved&&copied&&Nl(ReadDisk(moved))==text,"saved=True copied=True, same text","saved="+saved+" copied="+copied+" "+error);
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{SafeClose(window);}
    }

    // Case 12: the sweep reads <img> addresses the way a save does, entities included, in open documents and in drafts.
    static void RunPictureTagSweep(){
        string name="case12-tag-sweep",oldRoot=RecoveryStore.TestRoot;
        MainWindow window=null;
        try{
            string dir=Path.Combine(OutDir,name),staging=Path.Combine(dir,"staging"),recovery=Path.Combine(dir,"recovery");
            ResetFolder(dir);Directory.CreateDirectory(staging);Directory.CreateDirectory(recovery);
            MainWindow.ImageTempFolderOverride=staging;RecoveryStore.TestRoot=recovery;
            string open=Path.Combine(staging,"R&D.png"),drafted=Path.Combine(staging,"Kim's.png"),coded=Path.Combine(staging,"coded.png"),orphan=Path.Combine(staging,"orphan.png"),error;
            foreach(string file in new string[]{open,drafted,coded,orphan})WriteImage(file);
            string tail="`![c]("+RefOf(coded)+")`\n";
            window=NewWindow();
            ResetEditor(window,"<img src=\""+RefOf(open).Replace("&","&amp;")+"\" width=\"40\">\n\n"+tail);
            RecoveryStore.WriteSync(RecoveryStore.NewDraftId(),new RecoveryRecord {Name="draft",OriginalPath="",CodePage=65001,Newline="\n"},null,
                "<img src='"+RefOf(drafted).Replace("'","&#39;")+"'>\n");
            MakeStale(open,drafted,coded,orphan);
            var recycled=Swept(window,staging);
            Check(name+" only the unused picture is swept",recycled.Count==1&&recycled.Contains(orphan),orphan,String.Join(";",recycled.ToArray()));
            string target=Path.Combine(dir,"doc.md"),expected="<img src=\"doc/R&amp;D.png\" width=\"40\">\n\n"+tail;
            bool saved=SaveWith(window,false,target,out error);
            Check(name+" the saved address keeps its entity",saved&&Nl(ReadDisk(target))==expected&&File.Exists(Path.Combine(dir,"doc","R&D.png")),expected,
                "saved="+saved+" "+(File.Exists(target)?ReadDisk(target):"(no file)")+" "+error);
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{SafeClose(window);RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=oldRoot;}
    }

    // Case 13: a recovery draft taken after the addresses were rewritten and before the file is in place.
    static void RunRecoveryDuringSave(){
        string name="case13-recovery-during-save",oldRoot=RecoveryStore.TestRoot;
        MainWindow window=null;
        try{
            string dir=Path.Combine(OutDir,name),staging=Path.Combine(dir,"staging"),recovery=Path.Combine(dir,"recovery");
            ResetFolder(dir);Directory.CreateDirectory(staging);Directory.CreateDirectory(recovery);
            MainWindow.ImageTempFolderOverride=staging;RecoveryStore.TestRoot=recovery;
            string picture=Path.Combine(staging,"pasted.png"),target=Path.Combine(dir,"doc.md"),error;
            WriteImage(picture);
            string text="![a]("+RefOf(picture)+")\n",live=null,drafted=null,origin=null;
            window=NewWindow();
            Field<DispatcherTimer>(window,"recoveryTimer").Stop();
            ResetEditor(window,text);
            object tab=Field<object>(window,"activeDocument");
            string id=Field<string>(tab,"RecoveryId");
            MainWindow.AtomicWriteObserver=delegate(string phase){
                if(phase!="durable-temp")return;
                window.Dispatcher.Invoke(new Action(delegate{
                    live=Text(window);
                    if(!(bool)Call(window,"CaptureRecoveryDraft",tab,true))return;
                    var record=ReadDraft(id);
                    if(record!=null){drafted=record.Text;origin=record.OriginalPath;}
                }));
            };
            bool saved=SaveWith(window,false,target,out error);
            string written=File.Exists(target)?Nl(ReadDisk(target)):null;
            Check(name+" the save commits the rewritten address",saved&&written=="![a](doc/pasted.png)\n"&&Nl(live)==written,"![a](doc/pasted.png)","saved="+saved+" file="+written+" live="+live+" "+error);
            Check(name+" the draft of an unplaced document keeps the staged address",Nl(drafted)==text&&origin=="",text,"draft="+drafted+" path="+origin);
            Check(name+" the committed save leaves no draft",ReadDraft(id)==null,"no draft","draft kept");
            Source(window).Document.Insert(0,"later ");Pump();
            string plain=Path.Combine(dir,"doc.txt");
            drafted=origin=null;
            saved=SaveWith(window,true,plain,out error);
            MainWindow.AtomicWriteObserver=null;
            Check(name+" the draft of the next save holds the text of that save",saved&&Nl(drafted)=="later "+written&&origin==target,"later "+written+" "+target,"saved="+saved+" draft="+drafted+" path="+origin+" "+error);
            Source(window).Document.Insert(0,"again ");Pump();
            bool captured=(bool)Call(window,"CaptureRecoveryDraft",tab,true);
            var after=ReadDraft(id);
            Check(name+" the next draft follows the saved document",captured&&after!=null&&after.OriginalPath==plain&&Nl(after.Text)==Nl(Text(window)),Text(window)+" "+plain,after==null?"(no draft)":after.OriginalPath+" "+after.Text);
        }catch(Exception ex){Check(name+" run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        finally{MainWindow.AtomicWriteObserver=null;SafeClose(window);RecoveryStore.ReleaseTestOwner();RecoveryStore.TestRoot=oldRoot;}
    }

    static void WriteReport(){
        string marker=Path.Combine(OutDir,"image-save-"+(All?"PASS":"FAIL")+".txt");
        string opposite=Path.Combine(OutDir,"image-save-"+(All?"FAIL":"PASS")+".txt");
        try{if(File.Exists(opposite))File.Delete(opposite);}catch(Exception){}
        Report.Append('\n').Append("NOTES\n");
        Report.Append("- Each case points MainWindow.ImageTempFolderOverride at <dir>\\temp-images\\<case>, writes its own tiny PNGs there and saves an untitled document through the window's real Save (SaveTargetPicker seam) into <dir>\\<case>\\doc.md.\n");
        Report.Append("- case6 uses two tabs of one window (CreateTab/SwitchTab); case6w uses two MainWindow instances (TempImagesLinkedElsewhere reads Application.Current.Windows); case7 is a refused Save As (SaveTargetInUseNotice) whose picture is also linked by the other open window.\n");
        Report.Append("- Elapsed ").Append(Clock.ElapsedMilliseconds).Append(" ms.\n");
        File.WriteAllText(Path.Combine(OutDir,"image-save-probe.txt"),Report.ToString(),new UTF8Encoding(false));
        string head="ImageSaveProbe "+(All?"PASS":"FAIL")+"  "+Passes+" PASS, "+Fails+" FAIL, "+Clock.ElapsedMilliseconds+" ms\n";
        File.WriteAllText(marker,All?head:head+Failures.ToString(),new UTF8Encoding(false));
    }
    internal static int Run(string dir){
        OutDir=Path.GetFullPath(dir);
        Directory.CreateDirectory(OutDir);
        Clock=Stopwatch.StartNew();
        if(Application.Current==null)new Application {ShutdownMode=ShutdownMode.OnExplicitShutdown};
        Dispatcher.CurrentDispatcher.UnhandledException+=delegate(object sender,DispatcherUnhandledExceptionEventArgs args){DispatchError=args.Exception;args.Handled=true;};
        Report.Append("ImageSaveProbe  ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")).Append('\n');
        try{
            Directory.CreateDirectory(Path.Combine(OutDir,"temp-images"));
            RunCase("case1","```\n![a]({1})\n```\n",new bool[]{false});
            RunCase("case2","text `![a]({1})` more",new bool[]{false});
            RunCase("case3","![a]({1})\n\n```\n![b]({2})\n```\n![c]({3})",new bool[]{true,false,true});
            RunCase("case4","~~~md\n![a]({1})\n```\n![b]({2})\n~~~\n![c]({3})",new bool[]{false,false,true});
            RunCase("case5","![a]({1})",new bool[]{true});
            // Review cases (2026-11-04 web Argon): escaped backticks, quote blank lines, indented fences, CRLF.
            RunCase("caseA1","a \\` ![x]({1}) `b` end",new bool[]{true});
            // "\``" leaves a 1-backtick run that a 2-backtick closer cannot close (CommonMark): not code.
            RunCase("caseA2","\\``code ![x]({1}) `` tail",new bool[]{true});
            // "\```" leaves a 2-backtick run that the 2-backtick closer closes: code.
            RunCase("caseA3","\\```code ![x]({1}) `` tail",new bool[]{false});
            // Inline code stays on a single line in the renderer, 4-space lines and "> ~~~~" are not fenced in ReadFence.
            RunCase("caseB","`open ![x]({1})\n>\n![x]({2}) `close",new bool[]{true,true});
            RunCase("caseC","- item\n\n    ```\n    ![x]({1})\n    ```\n\n![x]({2})",new bool[]{true,true});
            RunCase("caseD",">\t~~~~\n> ![x]({1})\n> ~~~\n> ~~~~~\n![x]({2})",new bool[]{true,true});
            RunCase("caseListFence","- item\n  ```\n  ![x]({1})\n  ```",new bool[]{false});
            RunCase("caseQuoteFence","> ```\n> ![x]({1})\n> ```",new bool[]{true});
            RunCase("caseTwoLineBacktick","`open\n![x]({1})\nclose`",new bool[]{true});
            RunCase("caseTwoLineBacktick2","`![a]({1})\n![b]({2})`",new bool[]{true,true});
            RunCase("caseTableMismatch","| ` | ![p]({1}) | ` |\n| --- |\n| a | b |",new bool[]{false});
            RunCase("caseTableMismatchBody","| a | b |\n| --- |\n| ` | ![p]({1}) | ` |",new bool[]{false});
            RunCase("caseFrontMatter","---\ntitle: ![a]({1})\ncode: ```\n---\n![b]({2})",new bool[]{false,true});
            RunCase("caseE","```\r\n![a]({1})\r\n```\r\n![b]({2})",new bool[]{false,true});
            RunCase("caseEsc","\\![a]({1})\r\n\\\\![b]({2})\r\n\\\\\\![c]({3})\r\n\\\\\\\\![d]({4})",new bool[]{false,true,false,true});
            RunCase("caseEscClose1","`![a]({1})\\` ![b]({2})",new bool[]{false,true});
            RunCase("caseEscClose2","``![a]({1})\\`` ![b]({2})",new bool[]{false,true});
            RunCase("caseEscClose3","\\` ![a]({1}) ` ![b]({2}) `",new bool[]{true,false});
            RunCase("caseTableRow","| a | b | c |\n| --- | --- | --- |\n| ` | ![p]({1}) | ` |",new bool[]{true});
            RunCase("caseTableHeader","| ` | ![p]({1}) | ` |\n| --- | --- | --- |",new bool[]{true});
            RunCase("caseNonTablePipe","| ` | ![p]({1}) | ` |",new bool[]{false});
            RunCase("caseTableCellCodeAndImg","| code | img |\n| --- | --- |\n| `![a]({1})` | ![b]({2}) |",new bool[]{false,true});
            RunCase("caseTableEscPipe","| a | b |\n| --- | --- |\n| `![a]({1}) \\| ` | ![b]({2}) |",new bool[]{false,true});
            RunCase("caseHtmlTableLoneFence","<table>\n<tr><td>\n```\n</td></tr>\n</table>\n![a]({1})",new bool[]{true});
            RunCase("caseHtmlPreLoneFence","<pre>\n```\n</pre>\n![a]({1})",new bool[]{true});
            RunCase("caseDisplayMathLoneFence","$$\n```\n$$\n![a]({1})",new bool[]{true});
            RunCase("caseFrontMatterThenRealFence","---\ncode: ```\n---\n\n```\n![a]({1})\n```\n![b]({2})",new bool[]{false,true});
            RunCase("caseLinkLabelBacktick","[label `](https://example.com) ![a]({1}) `tail`",new bool[]{true});
            RunCase("caseInlineHtmlPre","<pre>![a]({1})</pre>\n![b]({2})",new bool[]{false,true});
            RunCase("caseInlineHtmlCode","<code>![a]({1})</code>\n![b]({2})",new bool[]{false,true});
            RunCase("caseUnfinishedImageNextLine","![unfinished](\n![ok]({1})",new bool[]{true});
            RunCase("caseUnfinishedImageSameLine","![unfinished]( ![ok]({1})",new bool[]{true});
            RunCase("caseTagQuotes","<img src=\"{1}\" width=\"300\">\n\n<img alt='x' src='{2}'>\n\ntext <img src={3} width=80> ![d]({4})",new bool[]{true,true,true,true});
            RunCase("caseTagLiteral","`<img src=\"{1}\">`\n\n<!-- <img src=\"{2}\"> -->\n\n\\<img src=\"{3}\">\n\n```\n<img src=\"{4}\">\n```\n\n<code><img src=\"{5}\"></code>\n\n<img src=\"{6}\">",new bool[]{false,false,false,false,false,true});
            RunCase("caseTagTables","| a | b |\n| --- | --- |\n| <img src=\"{1}\" width=\"20\"> | x |\n\n<table>\n<tr><td><img\n  src=\"{2}\"></td><td><a href=\"{3}\">o</a></td></tr>\n</table>",new bool[]{true,true,false});
            RunCase("caseTagBlocks","<p align=\"center\">\r\n<img src=\"{1}\">\r\n</p>\r\n\r\n<picture>\r\n<source srcset=\"{2} 2x\">\r\n<img src=\"{3}\">\r\n</picture>",new bool[]{true,true,true});
            RunCase("caseTagFrontMatter","---\ncover: <img src=\"{1}\">\n---\n<img src=\"{2}\">",new bool[]{false,true});
            RunShared("case6",false);
            RunShared("case6w",true);
            RunFailedShared();
            RunSaveUndoAndDraft();
            RunFailingHtmlExport();
            foreach(string kind in new string[]{"save","earlier","export"})RunPictureFolderClash(kind);
            RunPictureTagSaveAs();
            RunPictureTagSweep();
            RunRecoveryDuringSave();
            Check("r44-08-unc-no-recycle-bin",!ImageTempCleanup.SupportsRecycleBin(@"\\server\share\img.png"),"false",ImageTempCleanup.SupportsRecycleBin(@"\\server\share\img.png").ToString());
            if(DispatchError!=null)Check("dispatcher exception",false,"none",DispatchError.GetType().Name+": "+DispatchError.Message);
        }catch(Exception ex){Check("probe run",false,"no exception",ex.GetType().Name+": "+ex.Message);}
        MainWindow.ImageTempFolderOverride=null;
        Clock.Stop();
        Report.Append('\n').Append("SUMMARY: ").Append(Passes).Append(" PASS, ").Append(Fails).Append(" FAIL, ").Append(Clock.ElapsedMilliseconds).Append(" ms\n");
        WriteReport();
        return All?0:1;
    }
}
}
