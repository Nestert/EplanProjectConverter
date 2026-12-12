using System;
using System.Collections.Generic;
using Eplan.EplApi.ApplicationFramework;

namespace Company.EplAddin.ProjectBackup
{
    internal sealed class LicenseStatus
    {
        public bool IsAvailable { get; set; }
        public string DisplayName { get; set; }
    }

    internal static class LicenseGate
    {
        public static LicenseStatus Detect()
        {
            try
            {
                using (var license = new License())
                {
                    if (license.HasOption(LicenseOptions.APIExtension))
                    {
                        return new LicenseStatus { IsAvailable = true, DisplayName = "API Extension" };
                    }

                    foreach (var option in RuntimeOptions())
                    {
                        if (license.HasOption(option))
                        {
                            return new LicenseStatus { IsAvailable = true, DisplayName = option.ToString() };
                        }
                    }
                }
            }
            catch (Exception exception)
            {
                return new LicenseStatus
                {
                    IsAvailable = false,
                    DisplayName = "Проверка лицензии недоступна: " + exception.Message
                };
            }

            return new LicenseStatus
            {
                IsAvailable = false,
                DisplayName = "API Extension / API Runtime не обнаружена"
            };
        }

        private static IEnumerable<LicenseOptions> RuntimeOptions()
        {
            yield return LicenseOptions.APIRuntimeApplication0001;
            yield return LicenseOptions.APIRuntimeApplication0002;
            yield return LicenseOptions.APIRuntimeApplication0003;
            yield return LicenseOptions.APIRuntimeApplication0004;
            yield return LicenseOptions.APIRuntimeApplication0005;
            yield return LicenseOptions.APIRuntimeApplication0006;
            yield return LicenseOptions.APIRuntimeApplication0007;
            yield return LicenseOptions.APIRuntimeApplication0008;
        }
    }
}
