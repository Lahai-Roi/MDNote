using System;
using System.Windows;
namespace MDNote {public partial class MainWindow {
    bool RichCompositionLive{
        get{
            if(imeComposing)return true;
            if(source!=null&&source.Visibility==Visibility.Visible&&source.ImeBusy)return true;
            return false;
        }
    }
    bool CompositionOwnsStore(){return imeComposing||NativeCompositionOwnsStore();}
    bool NativeCompositionOwnsStore(){
        if(source==null||source.Visibility!=Visibility.Visible)return false;
        // The window's IMM context also reports composition in the find box; it cannot identify the editor as the owner.
        return source.ImeBusy||(source.TextArea.IsKeyboardFocusWithin&&source.ImeCompositionActive());
    }
}}
