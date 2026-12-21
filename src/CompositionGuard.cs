using System;
using System.Windows;
namespace MDNote {public partial class MainWindow {
    bool EditorOwnsComposition(){return imeComposing||NativeCompositionOwnsStore();}
    bool RichCompositionLive{get{return EditorOwnsComposition();}}
    bool CompositionOwnsStore(){return EditorOwnsComposition();}
    bool NativeCompositionOwnsStore(){
        if(source==null||source.Visibility!=Visibility.Visible)return false;
        // The window's IMM context also reports composition in the find box; it cannot identify the editor as the owner.
        return source.OwnsActiveComposition;
    }
}}
