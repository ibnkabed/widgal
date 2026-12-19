using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace Widgal
{
    // The optional lock screen widgets. Windows shows a widget on the lock screen only from an installed package, so
    // Widgal carries a small provider package (provider\, built by pack.ps1) inside its exe. Installing it is one
    // administrator approval: its certificate goes to the machine's Trusted People, then the package is added. Without
    // it, everything else in Widgal works as before. «Remove» takes both away again.
    static class LockScreen
    {
        public const string Package = "IbnKabed.WidgalWidgets", Cert = "CN=Widgal Widgets";
        public const string RuntimeLink = "https://learn.microsoft.com/windows/apps/windows-app-sdk/downloads";

        static bool? installed;
        static DateTime checkedAt = DateTime.MinValue;

        // Looked up at most once a minute: a package's folder under %LOCALAPPDATA%\Packages is there once it is added.
        public static bool Installed
        {
            get
            {
                if (installed == null || DateTime.Now - checkedAt > TimeSpan.FromMinutes(1))
                {
                    checkedAt = DateTime.Now;
                    try
                    {
                        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
                        installed = Directory.Exists(root) && Directory.GetDirectories(root, Package + "_*").Length > 0;
                    }
                    catch { installed = false; }
                }
                return installed.Value;
            }
        }

        public static bool Carried { get { return typeof(LockScreen).Assembly.GetManifestResourceInfo("lock-Widgal.msix") != null; } }

        // The Settings button: installs or removes, and says what happened in a short line.
        public static string Toggle(IWin32Window owner)
        {
            bool remove = Installed;
            if (!remove && !Carried) return "This build has no lock screen package.";
            var ask = remove
                ? "Remove the lock screen widgets? Windows asks for an administrator's approval once."
                : "Install the lock screen widgets?\n\nWindows asks for an administrator's approval once: Widgal adds its own signing certificate to this PC's Trusted People and installs a small package. «Remove» in Settings takes both away.";
            if (MessageBox.Show(owner, ask, "Widgal", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return remove ? "Installed" : "Not installed";
            string said = Run(remove);
            installed = null;
            return said;
        }

        static string Run(bool remove)
        {
            string dir = Path.Combine(Store.Local, "lock");
            string result = Path.Combine(dir, "result.txt");
            try
            {
                Directory.CreateDirectory(dir);
                if (File.Exists(result)) File.Delete(result);
                var ps = new StringBuilder();
                ps.Append("$ErrorActionPreference='Stop'; $log=@(); try { ");
                if (remove)
                {
                    ps.Append("Get-AppxPackage -AllUsers '" + Package + "' | Remove-AppxPackage -AllUsers; ");
                    ps.Append("Get-ChildItem Cert:\\LocalMachine\\TrustedPeople | Where-Object Subject -eq '" + Cert + "' | Remove-Item; ");
                    ps.Append("$log += 'removed' ");
                }
                else
                {
                    foreach (var name in new[] { "Widgal.msix", "Widgal.cer" })
                        using (var s = typeof(LockScreen).Assembly.GetManifestResourceStream("lock-" + name))
                        using (var f = File.Create(Path.Combine(dir, name))) s.CopyTo(f);
                    ps.Append("if (-not (Get-AppxPackage -AllUsers 'Microsoft.WindowsAppRuntime.1.8')) { $log += 'runtime missing' } else { ");
                    ps.Append("Import-Certificate -FilePath '" + Path.Combine(dir, "Widgal.cer") + "' -CertStoreLocation Cert:\\LocalMachine\\TrustedPeople | Out-Null; ");
                    ps.Append("Add-AppxPackage -Path '" + Path.Combine(dir, "Widgal.msix") + "' -ForceUpdateFromAnyVersion; ");
                    ps.Append("$log += 'installed' } ");
                }
                ps.Append("} catch { $log += ('failed: ' + $_.Exception.Message) } ");
                ps.Append("[IO.File]::WriteAllLines('" + result + "', [string[]]$log)");
                string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(ps.ToString()));
                var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded)
                { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
                using (var p = Process.Start(psi)) p.WaitForExit(180000);
                string said = File.Exists(result) ? File.ReadAllText(result).Trim() : "";
                Store.Log("lock screen: " + (said == "" ? "no approval" : said));
                if (said == "installed") return "Installed. Add Widgal 1-3 from the lock screen's widget settings.";
                if (said == "removed") return "Removed";
                if (said == "runtime missing")
                {
                    if (MessageBox.Show("The lock screen widgets need Microsoft's free Windows App Runtime 1.8. Open its download page?", "Widgal", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        Program.Open(RuntimeLink);
                    return "Needs the Windows App Runtime 1.8";
                }
                return said == "" ? "Not done: no administrator approval" : "Not done: " + said;
            }
            catch (System.ComponentModel.Win32Exception) { return "Not done: no administrator approval"; }
            catch (Exception e) { Store.Log("lock screen: " + e.Message); return "Not done: " + e.Message; }
            finally { try { foreach (var f in new[] { "Widgal.msix", "Widgal.cer" }) File.Delete(Path.Combine(dir, f)); } catch { } }
        }
    }
}
