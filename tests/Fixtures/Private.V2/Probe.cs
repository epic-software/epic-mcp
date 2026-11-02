namespace PrivateLib;
public static class Probe { public static string Version => typeof(Probe).Assembly.GetName().Version!.ToString(); }
