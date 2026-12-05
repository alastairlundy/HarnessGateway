namespace HarnessShifter.Launcher.Core.Configuration;

public sealed record ConfigFileWriteAction(string TargetPath, string Content) : ConfigurationAction;
