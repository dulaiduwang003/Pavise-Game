using System;
using System.IO;
using System.Security.Principal;
using System.Xml;

namespace PaviseApp
{
    // 只识别当前用户、单个登录触发器和单个程序动作。遇到其他账户或复合任务时不代为修改。
    internal sealed class StartupTaskDefinition
    {
        internal string Command, Arguments, WorkingDirectory, FallbackCommand = "", FallbackArguments = "";
        internal bool Enabled, Logon, TriggerDisabled, Highest, Interactive;

        internal static StartupTaskDefinition Read(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml)) return null;
            try
            {
                var doc = new XmlDocument { XmlResolver = null };
                doc.LoadXml(xml.TrimStart('\ufeff'));
                var root = doc.DocumentElement;
                if (root == null || root.LocalName != "Task") return null;
                var principals = root.SelectNodes("*[local-name()='Principals']/*");
                var actions = root.SelectNodes("*[local-name()='Actions']/*");
                var triggers = root.SelectNodes("*[local-name()='Triggers']/*");
                if (principals.Count != 1 || principals[0].LocalName != "Principal" ||
                    !SupportedActions(actions) || triggers.Count > 1) return null;
                var trigger = triggers.Count == 1 ? triggers[0] : null;
                if (trigger != null && trigger.LocalName != "LogonTrigger") return null;
                using (var user = WindowsIdentity.GetCurrent())
                {
                    string filter = Value(trigger, "UserId");
                    if (!MatchesUser(Value(principals[0], "UserId"), user) ||
                        (filter.Length > 0 && !MatchesUser(filter, user))) return null;
                }
                var command = Value(actions[0], "Command").Trim('"');
                if (string.IsNullOrEmpty(command) || !Path.IsPathRooted(command)) return null;
                string setting = Value(root.SelectSingleNode("*[local-name()='Settings']"), "Enabled");
                string enabled = Value(trigger, "Enabled");
                return new StartupTaskDefinition
                {
                    Command = command,
                    Arguments = Value(actions[0], "Arguments"),
                    WorkingDirectory = Value(actions[0], "WorkingDirectory").Trim('"'),
                    FallbackCommand = actions.Count == 2 ? Value(actions[1], "Command").Trim('"') : "",
                    FallbackArguments = actions.Count == 2 ? Value(actions[1], "Arguments") : "",
                    Enabled = setting.Length == 0 || Same(setting, "true") || setting == "1",
                    Logon = trigger != null,
                    TriggerDisabled = enabled.Length != 0 && !Same(enabled, "true") && enabled != "1",
                    Highest = Same(Value(principals[0], "RunLevel"), "HighestAvailable"),
                    Interactive = Same(Value(principals[0], "LogonType"), "InteractiveToken")
                };
            }
            catch { return null; }
        }

        internal static bool SupportedActions(XmlNodeList actions)
        {
            if (actions == null || actions.Count < 1 || actions.Count > 2 || actions[0].LocalName != "Exec") return false;
            return actions.Count == 1 || actions[1].LocalName == "Exec"
                && Value(actions[1], "Arguments").StartsWith(AutostartFallback.Argument + " ", StringComparison.OrdinalIgnoreCase);
        }

        internal bool FallbackMatches(string executable, string arguments)
        {
            return string.IsNullOrEmpty(executable) ? FallbackCommand.Length == 0
                : Same(FallbackCommand, executable) && Same(FallbackArguments, AutostartFallback.Argument + " " + arguments);
        }

        private static string Value(XmlNode parent, string name)
        {
            var child = parent == null ? null : parent.SelectSingleNode("*[local-name()='" + name + "']");
            return child == null ? "" : child.InnerText.Trim();
        }

        private static bool Same(string left, string right)
        {
            return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        }

        private static bool MatchesUser(string value, WindowsIdentity user)
        {
            return (user.User != null && Same(value, user.User.Value)) || Same(value, user.Name);
        }

        internal bool CanLaunch
        {
            get
            {
                return Enabled && Logon && !TriggerDisabled && Highest && Interactive &&
                    (WorkingDirectory.Length == 0 || Same(WorkingDirectory.TrimEnd('\\'), Path.GetDirectoryName(Command))) &&
                    File.Exists(Command);
            }
        }

        internal bool Matches(string executable, string arguments)
        {
            return Same(Command, executable) && Same(Arguments, arguments) && CanLaunch;
        }
    }
}
