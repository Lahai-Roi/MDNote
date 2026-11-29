#if !PROBES
// Release build only: the probe sources are not compiled, so these stand in for the few test-side
// members that product files still name. In the full (PROBES) build the real ones live in EditorTests.cs
// and MainWindowBench.cs. Nothing here changes what the product does at runtime.
namespace MDNote {
public partial class MainWindow {
    // Editor.cs reads this only under Program.IsSelfTest, which a release run never sets.
    readonly System.Collections.Generic.Queue<SaveChoice> queuedSaveChoices=new System.Collections.Generic.Queue<SaveChoice>();
    internal static long BenchProbeStart(){return 0;}
    internal static void BenchProbeEnd(string name,long start){}
}
}
#endif
