using System;
using System.Windows;
namespace MDNote {public partial class MainWindow {
    bool imeComposing{get{return source!=null&&source.ImeComposing;}}
    bool HasQueuedEditorActions(){return source!=null&&source.Visibility==Visibility.Visible&&source.HasQueuedCompositionActions;}
    bool MustQueueEditorAction(){return EditorOwnsComposition()||HasQueuedEditorActions();}
    bool RichCompositionLive{get{return EditorOwnsComposition();}}
    bool CompositionOwnsStore(){return EditorOwnsComposition();}
    bool EditorOwnsComposition(){
        if(source==null||source.Visibility!=Visibility.Visible)return false;
        // The window's IMM context also reports composition in the find box; it cannot identify the editor as the owner.
        return source.OwnsActiveComposition;
    }
}}
