// Run in Electric P8 with Scripts > Run, after the workspace has finished loading.
// Reads the current session only. Does not load the converter or invoke its commands.
using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Eplan.EplApi.Gui;
using Eplan.EplApi.Scripting;

public class InspectProjectConverterRegistration
{
    private const string ActionName = "CompanyProjectConverterOpen";

    [Start]
    public void Inspect()
    {
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Company", "EplanProjectConverter", "logs");
        Directory.CreateDirectory(directory);
        using (var process = Process.GetCurrentProcess())
        {
            string name = "registration-" + process.Id + "-" + Guid.NewGuid().ToString("N") + ".txt";
            using (var file = new FileStream(Path.Combine(directory, name), FileMode.CreateNew, FileAccess.Write))
            using (var log = new StreamWriter(file, Encoding.UTF8))
            {
                log.WriteLine("UTC " + DateTime.UtcNow.ToString("o"));
                log.WriteLine("EPLAN " + process.MainModule.FileVersionInfo.FileVersion);
                int modules = 0;
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.IsDynamic) continue;
                    var identity = assembly.GetName();
                    if (identity.Name != "Company.EplAddin.ProjectConverter" &&
                        identity.Name != "Company.EplanProjectConverter.Core") continue;
                    using (var stream = File.OpenRead(assembly.Location))
                    using (var hash = SHA256.Create())
                        log.WriteLine(identity.Name + " " + identity.Version + " SHA256 " +
                            BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", ""));
                    modules++;
                }
                log.WriteLine("Modules=" + modules);
                InspectRegistration(log);
                log.WriteLine("Buttons=" + InspectRibbon(log));
            }
        }
    }

    // Read only the three paths registered by EplApiModuleAction for this converter.
    // Do not include workstation paths in the report.
    private static void InspectRegistration(TextWriter log)
    {
        const string root = "STATION.EplanEplApiModule.";
        const string actions = root + "Services.AsmActions.";
        string[] keys = {
            root + "Module.Company@EplAddin@ProjectConverter.AssemblyPath",
            actions + "CompanyProjectConverterOpen.50.AssemblyPath",
            actions + "CompanyProjectConverterWorker.51.AssemblyPath"
        };
        string[] labels = { "AddIn", "Open", "Worker" };
        var settings = new Eplan.EplApi.Base.Settings();
        string first = null;
        for (int i = 0; i < keys.Length; i++)
        {
            string state = "absent";
            if (settings.ExistSetting(keys[i]))
            {
                string path = settings.GetStringSetting(keys[i], 0);
                if (i == 0) first = path;
                if (!string.Equals(Path.GetFileName(path), "Company.EplAddin.ProjectConverter.dll",
                    StringComparison.OrdinalIgnoreCase) || !string.Equals(path, first, StringComparison.OrdinalIgnoreCase))
                    state = "mismatch";
                else state = File.Exists(path) ? "present" : "file unavailable";
            }
            log.WriteLine(labels[i] + "=" + state);
        }
    }

    private static int InspectRibbon(TextWriter log)
    {
        int count = 0;
        using (var ribbon = new RibbonBar())
        {
            foreach (var tab in ribbon.Tabs)
            using (tab)
            {
                if (tab == null) continue;
                foreach (var group in tab.CommandGroups ?? new RibbonCommandGroup[0])
                using (group)
                {
                    if (group == null) continue;
                    var commands = group.GetCommands(false);
                    if (commands == null) continue;
                    foreach (var pair in commands)
                    using (var command = pair.Value)
                    {
                        if (command == null || !string.Equals((command.ActionCommandLine ?? "").Trim(),
                            ActionName, StringComparison.OrdinalIgnoreCase)) continue;
                        count++;
                        log.WriteLine(tab.Name + " > " + group.Name + " > " + command.Text);
                    }
                }
            }
        }
        return count;
    }
}
