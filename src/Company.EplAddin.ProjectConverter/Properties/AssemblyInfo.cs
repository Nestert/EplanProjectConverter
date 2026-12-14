using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

[assembly: AssemblyTitle("Company EPLAN Project Converter")]
[assembly: AssemblyCompany("Company")]
[assembly: AssemblyProduct("EPLAN Project Converter")]
[assembly: ComVisible(false)]
[assembly: Guid("00122208-561f-4de4-a9b4-e7e45c4a229c")]
[assembly: AssemblyVersion("1.3.0.10")]
[assembly: AssemblyFileVersion("1.3.0.10")]
#if EPLAN29
[assembly: AssemblyDescription("EPLAN 2.9")]
#elif EPLAN2023
[assembly: AssemblyDescription("EPLAN 2023")]
#elif EPLAN2025
[assembly: AssemblyDescription("EPLAN 2025")]
#elif EPLAN2026
[assembly: AssemblyDescription("EPLAN 2026")]
#else
#error Unsupported EPLAN platform
#endif
#if EPLAN2025 || EPLAN2026
[assembly: TargetFramework(".NETFramework,Version=v4.8.1", FrameworkDisplayName = ".NET Framework 4.8.1")]
#else
[assembly: TargetFramework(".NETFramework,Version=v4.7.2", FrameworkDisplayName = ".NET Framework 4.7.2")]
#endif
#if EPLAN_RUNTIME_SIGNED
[assembly: Eplan.EplApi.Starter.EplanSignedAssemblyAttribute(true)]
#endif
