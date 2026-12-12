using System;
using Eplan.EplApi.Gui;

namespace Company.EplAddin.Shared
{
    // Linked into each add-in so either package can be installed independently.
    internal static class CompanyRibbon
    {
        public const string TabName = "Плагины";
        public const string GroupName = "Инструменты проекта";

        public static void EnsureCommand(RibbonBar ribbon, string action, string legacyAction, string text, string tooltip)
        {
            uint keepId = 0;
            using (var tab = ribbon.GetTab(TabName) ?? ribbon.AddTab(TabName))
            {
                if (tab == null)
                {
                    throw new InvalidOperationException("Не удалось создать вкладку " + TabName);
                }

                using (var group = tab.GetCommandGroup(GroupName) ?? tab.AddCommandGroup(GroupName))
                {
                    if (group == null)
                    {
                        throw new InvalidOperationException("Не удалось создать группу " + GroupName);
                    }

                    var commands = group.GetCommands(false);
                    if (commands != null)
                    {
                        foreach (var item in commands)
                        {
                            using (var command = item.Value)
                            {
                                if (command != null && keepId == 0 && IsAction(command.ActionCommandLine, action))
                                {
                                    keepId = command.ID;
                                }
                            }
                        }
                    }

                    if (keepId == 0)
                    {
                        using (var info = new RibbonCommandInfo(text, action))
                        using (var icon = new RibbonIcon(CommandIcon.TaskList))
                        {
                            info.Tooltip = tooltip;
                            info.Description = tooltip;
                            using (var command = group.AddCommand(info, icon))
                            {
                                if (command == null)
                                {
                                    throw new InvalidOperationException("Не удалось добавить команду " + action);
                                }

                                keepId = command.ID;
                            }
                        }
                    }
                }
            }

            // Only remove old buttons after the destination button exists.
            RemoveOwnedCommands(ribbon, action, legacyAction, keepId);
        }

        public static void RemoveOwnedCommands(RibbonBar ribbon, string action, string legacyAction, uint keepId)
        {
            foreach (var tab in ribbon.Tabs ?? new RibbonTab[0])
            {
                using (tab)
                {
                    if (tab == null)
                    {
                        continue;
                    }

                    foreach (var group in tab.CommandGroups ?? new RibbonCommandGroup[0])
                    {
                        using (group)
                        {
                            if (group == null || !group.IsCustom)
                            {
                                continue;
                            }

                            var commands = group.GetCommands(false);
                            if (commands == null)
                            {
                                continue;
                            }

                            foreach (var item in commands)
                            {
                                using (var command = item.Value)
                                {
                                    if (command == null || command.ID == keepId)
                                    {
                                        continue;
                                    }

                                    if (IsAction(command.ActionCommandLine, action) || IsAction(command.ActionCommandLine, legacyAction))
                                    {
                                        command.Remove();
                                    }
                                }
                            }
                        }
                    }
                }
            }

            // EPLAN's built-in Extensions/API group has its own removal API.
            RemoveApiCommandIfPresent(ribbon, action);
            RemoveApiCommandIfPresent(ribbon, legacyAction);
        }

        private static void RemoveApiCommandIfPresent(RibbonBar ribbon, string action)
        {
            try
            {
                ribbon.RemoveCommand(action);
            }
            catch (NullReferenceException)
            {
                // EPLAN 2023 may call RibbonCommand.Remove on a missing API
                // command. Absence is expected after migration or on a clean
                // workspace; do not fail registration of the new button.
            }
        }

        private static bool IsAction(string commandLine, string action)
        {
            return string.Equals((commandLine ?? string.Empty).Trim(), action, StringComparison.OrdinalIgnoreCase);
        }
    }
}
