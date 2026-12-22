using System.Security;

namespace Alchemy;

/// <summary>
/// "Convert with Alchemy" in Finder's right-click menu: a Quick Action (an Automator workflow in ~/Library/Services) that hands the selected files to the app.
/// Needs no certificate. In tests (CREAPS_DATA_DIR) a sandbox folder is used instead of the real one.
/// </summary>
public static class Finder
{
    static bool Allowed => OperatingSystem.IsMacOS() || AppPaths.IsOverride;
    /// <summary>The action's name in every language: Finder shows the folder's name, so only one of them exists at a time.</summary>
    static IEnumerable<string> Folders => Loc.Languages.Select(l => PathOf(Loc.Read(l)["shell.convertWith"]));
    static string PathOf(string name) => Path.Combine(AppPaths.Services, name + ".workflow");
    static string Mine => PathOf(Loc.T("shell.convertWith"));

    public static bool On => Allowed && Folders.Any(Directory.Exists);

    public static bool Set(bool on)
    {
        if (!Allowed) return false;
        try
        {
            foreach (var f in Folders) if (Directory.Exists(f)) Directory.Delete(f, true);
            if (on)
            {
                var c = Path.Combine(Mine, "Contents"); Directory.CreateDirectory(c);
                File.WriteAllText(Path.Combine(c, "Info.plist"), Info(Loc.T("shell.convertWith")));
                File.WriteAllText(Path.Combine(c, "document.wflow"), Workflow);
            }
            // tells the system that the list of services changed
            if (!AppPaths.IsOverride) _ = Files.Tool("/System/Library/CoreServices/pbs", 20_000, "-update");
            return true;
        }
        catch (Exception e) { Ff.Log("quick action: " + e.Message); return false; }
    }

    /// <summary>At start and after a language change: on by default for an installed copy, and always with the current name.</summary>
    public static void Refresh()
    {
        if (AppPaths.IsOverride || !OperatingSystem.IsMacOS()) return;
        bool want = On || Program.S.ContextMenu == null && MacUpdate.Installed;
        if (want && !Directory.Exists(Mine)) Set(true);
    }

    const string Header = """
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0"><dict>

        """;

    static string Info(string name) => Header + $"""
          <key>NSServices</key><array><dict>
            <key>NSBackgroundColorName</key><string>background</string>
            <key>NSIconName</key><string>NSActionTemplate</string>
            <key>NSMenuItem</key><dict><key>default</key><string>{SecurityElement.Escape(name)}</string></dict>
            <key>NSMessage</key><string>runWorkflowAsService</string>
            <key>NSRequiredContext</key><dict><key>NSApplicationIdentifier</key><string>com.apple.finder</string></dict>
            <key>NSSendFileTypes</key><array><string>public.item</string></array>
          </dict></array>
        </dict></plist>

        """;

    // "Run Shell Script" with the files as arguments; open(1) starts Alchemy if needed and passes them on like a drop on the Dock icon
    const string Workflow = Header + """
          <key>AMApplicationBuild</key><string>521</string>
          <key>AMApplicationVersion</key><string>2.10</string>
          <key>AMDocumentVersion</key><string>2</string>
          <key>actions</key><array><dict>
            <key>action</key><dict>
              <key>AMAccepts</key><dict><key>Container</key><string>List</string><key>Optional</key><true/><key>Types</key><array><string>com.apple.cocoa.string</string></array></dict>
              <key>AMActionVersion</key><string>2.0.3</string>
              <key>AMApplication</key><array><string>Automator</string></array>
              <key>AMParameterProperties</key><dict><key>COMMAND_STRING</key><dict/><key>CheckedForUserDefaultShell</key><dict/><key>inputMethod</key><dict/><key>shell</key><dict/><key>source</key><dict/></dict>
              <key>AMProvides</key><dict><key>Container</key><string>List</string><key>Types</key><array><string>com.apple.cocoa.string</string></array></dict>
              <key>ActionBundlePath</key><string>/System/Library/Automator/Run Shell Script.action</string>
              <key>ActionName</key><string>Run Shell Script</string>
              <key>ActionParameters</key><dict>
                <key>COMMAND_STRING</key><string>/usr/bin/open -b Creaps.Alchemy "$@"</string>
                <key>CheckedForUserDefaultShell</key><true/>
                <key>inputMethod</key><integer>1</integer>
                <key>shell</key><string>/bin/sh</string>
                <key>source</key><string></string>
              </dict>
              <key>BundleIdentifier</key><string>com.apple.RunShellScript</string>
              <key>CFBundleVersion</key><string>2.0.3</string>
              <key>CanShowSelectedItemsWhenRun</key><false/>
              <key>CanShowWhenRun</key><true/>
              <key>Category</key><array><string>AMCategoryUtilities</string></array>
              <key>Class Name</key><string>RunShellScriptAction</string>
              <key>InputUUID</key><string>5B0E6C1A-6E0B-4B5E-9C5B-0B7C2B8E1A01</string>
              <key>Keywords</key><array><string>Shell</string><string>Script</string><string>Command</string><string>Run</string><string>Unix</string></array>
              <key>OutputUUID</key><string>5B0E6C1A-6E0B-4B5E-9C5B-0B7C2B8E1A02</string>
              <key>UUID</key><string>5B0E6C1A-6E0B-4B5E-9C5B-0B7C2B8E1A03</string>
              <key>UnlocalizedApplications</key><array><string>Automator</string></array>
              <key>arguments</key><dict/>
              <key>isViewVisible</key><integer>1</integer>
            </dict>
            <key>isViewVisible</key><integer>1</integer>
          </dict></array>
          <key>connectors</key><dict/>
          <key>workflowMetaData</key><dict>
            <key>applicationBundleIDsByPath</key><dict/>
            <key>applicationPaths</key><array/>
            <key>inputTypeIdentifier</key><string>com.apple.Automator.fileSystemObject</string>
            <key>outputTypeIdentifier</key><string>com.apple.Automator.nothing</string>
            <key>presentationMode</key><integer>15</integer>
            <key>processesInput</key><integer>0</integer>
            <key>serviceApplicationBundleID</key><string>com.apple.finder</string>
            <key>serviceApplicationPath</key><string>/System/Library/CoreServices/Finder.app</string>
            <key>serviceInputTypeIdentifier</key><string>com.apple.Automator.fileSystemObject</string>
            <key>serviceOutputTypeIdentifier</key><string>com.apple.Automator.nothing</string>
            <key>serviceProcessesInput</key><integer>0</integer>
            <key>systemImageName</key><string>NSActionTemplate</string>
            <key>useAutomaticInputType</key><integer>0</integer>
            <key>workflowTypeIdentifier</key><string>com.apple.Automator.servicesMenu</string>
          </dict>
        </dict></plist>

        """;
}
