#if !PROBES
namespace MDNote {
public partial class MainWindow {
    internal static long BenchProbeStart(){return 0;}
    internal static void BenchProbeEnd(string name,long start){}
}
}
#endif
