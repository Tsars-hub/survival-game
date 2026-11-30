using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace DeadAlive.EditorTools
{
    /// <summary>Runs git in the project root (used to keep the GitHub repository in sync). Never force-pushes.</summary>
    public static class GitTools
    {
        public static string ProjectRoot => Directory.GetParent(Application.dataPath).FullName;

        /// <summary>Runs git with the given arguments and returns exit code + combined output.</summary>
        public static int Run(string args, out string output, int timeoutMs = 120000)
        {
            var psi = new ProcessStartInfo("git", args)
            {
                WorkingDirectory = ProjectRoot,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (var p = Process.Start(psi))
            {
                var stdout = p.StandardOutput.ReadToEndAsync();
                var stderr = p.StandardError.ReadToEndAsync();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } output = "timeout"; return -1; }
                output = (stdout.Result + stderr.Result).Trim();
                return p.ExitCode;
            }
        }

        public static string Run(string args)
        {
            int code = Run(args, out string o);
            return $"[git {args}] exit {code}\n{o}";
        }

        /// <summary>Stages the given paths, commits (skips if nothing staged) and pushes main. Returns a short report.</summary>
        public static string CommitAndPush(string message, params string[] paths)
        {
            AssetDatabase.SaveAssets();
            var sb = new System.Text.StringBuilder();
            foreach (var p in paths) { Run($"-c core.safecrlf=false add -- \"{p}\"", out string o); }
            if (Run("diff --cached --quiet", out _) == 0) return "Nothing to commit.";
            Run("diff --cached --shortstat", out string stat);
            sb.AppendLine(stat);
            int c = Run($"commit -q -m \"{message.Replace("\"", "'")}\"", out string co);
            sb.AppendLine($"commit exit {c} {co}");
            int pu = Run("push origin main", out string po);
            sb.AppendLine($"push exit {pu} {po}");
            Run("rev-parse --short HEAD", out string head);
            Run("rev-parse --short origin/main", out string remote);
            sb.Append($"HEAD {head} / origin/main {remote}");
            return sb.ToString();
        }

        [MenuItem("Dead Alive/Git/Status")]
        private static void Status() => UnityEngine.Debug.Log(Run("status -sb"));
    }
}
