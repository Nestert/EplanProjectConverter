using System;
using System.Collections.Generic;
using System.IO;

internal static class UninstallTests
{
    private const string Name = "Company.EplAddin.ProjectConverter";
    private const string PathToAddin = @"D:\My Folder\BIN\Company.EplAddin.ProjectConverter.dll";
    private const string Identity = Name + ", Version=1.3.0.7, Culture=neutral, PublicKeyToken=null";

    private static void Reject(int index, Dictionary<string, string> data)
    {
        try { RepairConverterUninstall.Validate(index, data, PathToAddin, Identity); }
        catch (InvalidDataException) { return; }
        throw new Exception("Accepted unexpected settings for " + index);
    }

    public static void Main()
    {
        string[] names = { "OpenProjectConverterAction", "ConversionWorkerAction", "ProjectConverterAddIn" };
        for (int i = 0; i < names.Length; i++)
        {
            var data = new Dictionary<string, string> {
                { "AssemblyPath", PathToAddin.ToLowerInvariant() }, { "AssemblyName", Identity },
                { "TypeName", Name + "." + names[i] }
            };
            if (i == 2) data.Add("LoadOnStart", "");
            else
            {
                data.Add("ModuleName", Name);
                foreach (string key in new[] { "EnableCondition", "ActionLicense", "CheckInterface", "EnableInterface" })
                    data.Add(key, "");
            }
            RepairConverterUninstall.Validate(i, data, PathToAddin, Identity);
            foreach (string key in data.Keys)
            {
                var missing = new Dictionary<string, string>(data);
                missing.Remove(key);
                Reject(i, missing);
                if (data[key].Length == 0) continue;
                var changed = new Dictionary<string, string>(data);
                changed[key] = key == "AssemblyPath" ? PathToAddin.Replace("My Folder", "Other") : data[key] + "x";
                Reject(i, changed);
            }
            data.Add("Unexpected.Setting", "x");
            Reject(i, data);
        }
        Console.WriteLine("PASS Three owned nodes, paths, module, type, version, missing and extra settings");
    }
}
