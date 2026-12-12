using System;
using System.Collections.Generic;
using System.Linq;

namespace Company.EplanProjectBackup.Core
{
    public sealed class ProjectSession
    {
        public string UserName { get; set; }

        // Null when the API does not report it.
        public string ComputerName { get; set; }
    }

    public sealed class SessionCheck
    {
        public SessionCheck()
        {
            Sessions = new List<ProjectSession>();
        }

        public bool Determined { get; set; }

        public List<ProjectSession> Sessions { get; set; }

        public string Error { get; set; }

        // For the log only: failing API step and the full exception text.
        public string ErrorDetail { get; set; }

        // The project is open in this EPLAN instance.
        public bool OpenLocally { get; set; }
    }

    public sealed class SessionVerdict
    {
        public bool Free { get; set; }

        public string BusyReason { get; set; }
    }

    // BK-20/21: back up only when the current EPLAN session is the only one; any doubt means busy.
    public static class SessionPolicy
    {
        private const string UndeterminedPrefix = "не удалось определить пользователей проекта: ";

        public static SessionVerdict Evaluate(SessionCheck check, string currentUser, string currentComputer, bool computerIdentifiesSession)
        {
            if (check == null || !check.Determined)
            {
                return Busy(UndeterminedPrefix + (check == null || string.IsNullOrEmpty(check.Error) ? "нет ответа EPLAN" : check.Error));
            }

            var sessions = check.Sessions ?? new List<ProjectSession>();
            if (sessions.Count == 0)
            {
                return Busy(UndeterminedPrefix + "список пользователей пуст");
            }

            var me = Login(currentUser);
            var mine = sessions.Where(s => IsMine(s, me, currentComputer, computerIdentifiesSession)).ToList();
            if (mine.Count == 0)
            {
                return Busy(UndeterminedPrefix + "собственный сеанс не найден");
            }

            var others = sessions.Where(s => !mine.Contains(s)).ToList();
            if (mine.Count > 1)
            {
                // Identical entries cannot be told apart: another EPLAN window of the same user.
                others.AddRange(mine.Skip(1));
            }

            if (others.Count == 0)
            {
                return new SessionVerdict { Free = true, BusyReason = string.Empty };
            }

            var names = others.Select(s => Login(s.UserName)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            return Busy("в проекте работают " + string.Join(", ", names));
        }

        private static bool IsMine(ProjectSession session, string me, string computer, bool computerIdentifiesSession)
        {
            if (!string.Equals(Login(session.UserName), me, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            return !computerIdentifiesSession ||
                   string.Equals((session.ComputerName ?? string.Empty).Trim(), (computer ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static string Login(string userName)
        {
            var value = (userName ?? string.Empty).Trim();
            var slash = value.LastIndexOf('\\');
            return slash >= 0 ? value.Substring(slash + 1) : value;
        }

        private static SessionVerdict Busy(string reason)
        {
            return new SessionVerdict { Free = false, BusyReason = reason };
        }
    }
}
