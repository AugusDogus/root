using RootEngineProbe;

internal static class HistoryInkTests
{
    public static void Run()
    {
        const string native = "<link=\"focus\"><color=#CC6633>Cat</color> <sprite=3> <#008D3FFF>Alliance</color></link>";
        const string expected = "<link=\"focus\"><color=#77391A>Cat</color> <sprite=3> <#005724FF>Alliance</color></link>";
        if (HistoryInk.Apply(native) != expected || HistoryInk.Apply(expected) != expected)
            throw new Exception("Action log colors must darken once, preserving links, alpha and icons.");
        const string untouched = "<color=#16110A>Turn 8</color> <sprite color=#FFFFFF> #cc6633 <color=bad> <noparse><#FFFFFF></noparse>";
        if (HistoryInk.Apply(untouched) != untouched)
            throw new Exception("Action log rewrote an icon, literal text or readable color.");
    }
}
