using System;
using Company.EplanProjectConverter.Core;

namespace Company.EplAddin.ProjectConverter
{
    // The preparation stays in memory. Only the registered action on this same
    // UI thread may take it, and only once during the synchronous Execute call.
    internal sealed class OfflineAction
    {
        [ThreadStatic]
        private static OfflineAction _current;

        private readonly string _token = Guid.NewGuid().ToString("N");
        private Func<WorkerReply> _import;
        private WorkerReply _reply;

        internal static WorkerReply Dispatch(Func<WorkerReply> import, Func<string, bool> execute)
        {
            if (_current != null) throw new InvalidOperationException("Уже выполняется импорт.");
            var pending = new OfflineAction { _import = import };
            _current = pending;
            try
            {
                if (!execute(pending._token) || pending._reply == null)
                    throw new InvalidOperationException("EPLAN не подтвердил выполнение команды импорта. Проверьте регистрацию конвертера.");
                return pending._reply;
            }
            finally { _current = null; }
        }

        internal static bool Invoke(string token)
        {
            var pending = _current;
            if (pending == null || pending._token != token || pending._import == null) return false;
            var import = pending._import;
            pending._import = null;
            pending._reply = import();
            return pending._reply != null;
        }
    }
}
