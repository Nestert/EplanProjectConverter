using System;
using Eplan.EplApi.Gui;
#if !EPLAN29
using Company.EplAddin.Shared;
#endif

namespace Company.EplAddin.ProjectConverter
{
    internal static class ConverterRibbon
    {
        private const string Caption = "Конвертация проекта";
        private const string Command = OpenProjectConverterAction.ActionName;

#if EPLAN29
        // EPLAN 2.9 uses the dynamic Utilities menu. Only touch this command.
        public static void Start()
        {
            using (var menu = new Menu())
            {
                menu.RemoveMenuItem(Caption, Command);
                menu.AddMenuItem(Caption, Command);
            }
        }

        public static void Stop()
        {
            // No delayed Ribbon actions on this platform.
        }

        public static void Remove()
        {
            using (var menu = new Menu())
            {
                menu.RemoveMenuItem(Caption, Command);
            }
        }
#else
        private static System.Windows.Forms.Timer _timer;
        private static int _tick;

        public static void Start()
        {
            Stop();
            _tick = 0;
            _timer = new System.Windows.Forms.Timer { Interval = 5000 };
            _timer.Tick += OnTick;
            _timer.Start();
            using (var ribbon = new RibbonBar())
            {
                var current = _timer;
                ribbon.AddDelayedAction(delegate
                {
                    if (_timer == current)
                    {
                        Ensure("delayed-action");
                    }
                });
            }
        }

        public static void Stop()
        {
            if (_timer != null)
            {
                _timer.Stop();
                _timer.Tick -= OnTick;
                _timer.Dispose();
                _timer = null;
            }
        }

        public static void Remove()
        {
            using (var ribbon = new RibbonBar())
            {
                // The converter has no previous action name.
                CompanyRibbon.RemoveOwnedCommands(ribbon, Command, Command, 0);
            }
        }

        private static void OnTick(object sender, EventArgs args)
        {
            _tick++;
            if (_tick == 1)
            {
                Ensure("delayed-5s");
            }
            else if (_tick == 3)
            {
                Ensure("delayed-15s");
                Stop();
            }
        }

        private static void Ensure(string phase)
        {
            try
            {
                using (var ribbon = new RibbonBar())
                {
                    CompanyRibbon.EnsureCommand(ribbon, Command, Command, Caption,
                        "Проверить версию архива, обновить проект или подготовить его для передачи");
                }
                ConverterLog.Info("ribbon.command", "phase=" + phase + "; result=success");
            }
            catch (Exception error)
            {
                ConverterLog.Info("ribbon.command.failed", error.Message);
            }
        }
#endif
    }
}
