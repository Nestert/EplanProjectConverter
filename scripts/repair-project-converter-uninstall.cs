// EPLAN 2023. Run only via repair-project-converter-uninstall.ps1 after a failed
// EplApiModuleAction uninstall. Never installed as an action or loaded on startup.
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows.Forms;
using Eplan.EplApi.ApplicationFramework;
using Eplan.EplApi.Base;
using Eplan.EplApi.Scripting;

public class RepairConverterUninstall
{
    private const string Module = "Company.EplAddin.ProjectConverter";
    private const string Actions = "STATION.EplanEplApiModule.Services.AsmActions.";
    private static readonly string[] Nodes = {
        Actions + "CompanyProjectConverterOpen", Actions + "CompanyProjectConverterWorker",
        "STATION.EplanEplApiModule.Module.Company@EplAddin@ProjectConverter"
    };
    private static readonly string[] Suffix = { ".50.", ".51.", "." };
    private static readonly string[] Types = { "OpenProjectConverterAction", "ConversionWorkerAction", "ProjectConverterAddIn" };

    internal static void Validate(int index, Dictionary<string, string> settings, string dll, string identity)
    {
        string[] names = index == 2
            ? new[] { "AssemblyName", "AssemblyPath", "TypeName", "LoadOnStart" }
            : new[] { "AssemblyName", "AssemblyPath", "TypeName", "ModuleName",
                "ActionLicense", "EnableCondition", "CheckInterface", "EnableInterface" };
        if (settings.Count != names.Length || !Array.TrueForAll(names, settings.ContainsKey) ||
            !string.Equals(settings["AssemblyPath"], dll, StringComparison.OrdinalIgnoreCase) ||
            settings["AssemblyName"] != identity || settings["TypeName"] != Module + "." + Types[index] ||
            (index != 2 && settings["ModuleName"] != Module))
            throw new InvalidDataException("Unexpected registration: " + Nodes[index]);
    }

    private static string Hash(string file)
    {
        using (var stream = File.OpenRead(file))
        using (var hash = SHA256.Create())
            return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "");
    }

    private static Assembly CheckAssembly(string name, string path)
    {
        Assembly actual = null;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic || assembly.GetName().Name != name) continue;
            if (actual != null) throw new InvalidDataException("Duplicate module " + name);
            actual = assembly;
        }
        if (actual == null || !actual.GetName().Version.ToString().StartsWith("1.3.0.", StringComparison.Ordinal) ||
            FileVersionInfo.GetVersionInfo(path).Comments != "EPLAN 2023" || Hash(actual.Location) != Hash(path))
            throw new InvalidDataException("Not running this package: " + name);
        return actual;
    }

    private static void Export(int index, Settings settings, string dll, string identity, string destination)
    {
        using (var node = new SettingNode(Nodes[index]))
        {
            var names = new StringCollection();
            node.GetListOfAllSettings(ref names, true);
            var fields = new Dictionary<string, string>();
            string prefix = Nodes[index] + Suffix[index];
            foreach (string name in names)
            {
                if (!name.StartsWith(prefix, StringComparison.Ordinal)) throw new InvalidDataException(name);
                string key = name.Substring(prefix.Length);
                fields.Add(key, key.EndsWith("Name", StringComparison.Ordinal) || key == "AssemblyPath"
                    ? settings.GetStringSetting(name, 0) : "");
            }
            Validate(index, fields, dll, identity);
            if (File.Exists(destination)) throw new IOException("Export exists.");
            node.Write(destination);
            if (new FileInfo(destination).Length == 0) throw new InvalidDataException("Empty export.");
        }
    }

    private static void Remove(string package, string folder, StreamWriter log)
    {
        using (var host = Process.GetCurrentProcess())
            if (host.MainModule.FileVersionInfo.FileVersion != "2023.0.3.19351")
                throw new InvalidOperationException("Unsupported EPLAN build.");
        foreach (Form window in System.Windows.Forms.Application.OpenForms)
            if (window.GetType().Assembly.GetName().Name == Module)
                throw new InvalidOperationException("Close Project Converter.");
        string bin = Path.Combine(package, "BIN");
        string dll = Path.Combine(bin, Module + ".dll");
        var addin = CheckAssembly(Module, dll);
        var core = CheckAssembly("Company.EplanProjectConverter.Core", Path.Combine(bin, "Company.EplanProjectConverter.Core.dll"));
        if (core.GetName().Version != addin.GetName().Version) throw new InvalidDataException("Version mismatch.");
        var settings = new Settings();
        const string addon = "STATION.AF.ApiModules.CompanyEplanProjectConverter";
        if (settings.ExistSetting(addon) && settings.GetStringSetting(addon, 0) != Module)
            throw new InvalidOperationException("Unregister the managed add-on first.");

        // Complete and re-read all three exports before removing even the first command.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < Nodes.Length; i++)
            {
                string first = Path.Combine(folder, i + ".xml");
                string file = pass == 0 ? first : Path.Combine(folder, "check-" + i + ".xml");
                Export(i, settings, dll, addin.FullName, file);
                if (pass == 1 && Hash(first) != Hash(file)) throw new IOException("Settings changed.");
            }
        }
        log.WriteLine("Verified " + addin.FullName);
        var plugin = (IEplAddIn)Activator.CreateInstance(addin.GetType(Module + "." + Types[2], true));
        if (!plugin.OnUnregister()) throw new InvalidOperationException("Ribbon cleanup failed.");
        for (int i = 0; i < Nodes.Length; i++)
        {
            using (var node = new SettingNode(Nodes[i])) node.ResetNode();
            if (settings.ExistSetting(Nodes[i] + Suffix[i] + "AssemblyPath"))
                throw new InvalidOperationException("Registration retained: " + Nodes[i]);
            log.WriteLine("Removed " + Nodes[i]);
        }
    }

    [Start]
    public void Run(ActionCallingContext context)
    {
        string package = "", request = "";
        context.GetParameter("ConverterPackage", ref package);
        context.GetParameter("ConverterRequest", ref request);
        Guid id;
        if (!Guid.TryParseExact(request, "N", out id) || string.IsNullOrWhiteSpace(package) ||
            !Path.IsPathRooted(package)) throw new InvalidOperationException("Use the repair launcher.");
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Company", "EplanProjectConverter", "uninstall", id.ToString("N"));
        Directory.CreateDirectory(folder);
        using (var stream = new FileStream(Path.Combine(folder, "result.txt"), FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        using (var log = new StreamWriter(stream))
        {
            log.AutoFlush = true;
            try
            {
                Remove(Path.GetFullPath(package), folder, log);
                log.WriteLine("REMOVED");
            }
            catch (Exception error)
            {
                log.WriteLine("STOP " + error.GetBaseException().Message);
            }
        }
    }
}
