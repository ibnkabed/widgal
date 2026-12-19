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

        // The package is added for this user, with no approval; only the certificate needs the administrator, since it
        // goes to the machine's Trusted People. Removing goes the other way round.
        public static string Run(bool remove)
        {
            string dir = Path.Combine(Store.Local, "lock");
            try
            {
                Directory.CreateDirectory(dir);
                string cer = Path.Combine(dir, "Widgal.cer"), msix = Path.Combine(dir, "Widgal.msix");
                if (remove)
                {
                    string a = Ps("Get-AppxPackage '" + Package + "' | Remove-AppxPackage; if (Get-AppxPackage '" + Package + "') { 'still there' } else { 'ok' }", false);
                    string c = Ps("Get-ChildItem Cert:\\LocalMachine\\TrustedPeople | Where-Object Subject -eq '" + Cert + "' | Remove-Item; 'ok'", true, true);
                    installed = null;
                    Store.Log("lock screen remove: package " + a + ", certificate " + c);
                    if (a != "ok") return "Not done: the package " + a;
                    return c == "ok" ? "Removed" : "Removed the widgets; the certificate stays (" + c + ")";
                }
                if (Ps("if (Get-AppxPackage 'Microsoft.WindowsAppRuntime.1.8') { 'ok' } else { 'missing' }", false) != "ok")
                {
                    if (MessageBox.Show("The lock screen widgets need Microsoft's free Windows App Runtime 1.8. Open its download page?", "Widgal", MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes)
                        Program.Open(RuntimeLink);
                    return "Needs the Windows App Runtime 1.8";
                }
                foreach (var name in new[] { "Widgal.msix", "Widgal.cer" })
                    using (var s = typeof(LockScreen).Assembly.GetManifestResourceStream("lock-" + name))
                    using (var f = File.Create(Path.Combine(dir, name))) s.CopyTo(f);
                string trusted = Ps("Import-Certificate -FilePath '" + cer + "' -CertStoreLocation Cert:\\LocalMachine\\TrustedPeople | Out-Null; 'ok'", true, true);
                if (trusted != "ok") { Store.Log("lock screen: certificate " + trusted); return trusted == "" ? "Not done: no administrator approval" : "Not done: " + trusted; }
                string added = Ps("Add-AppxPackage -Path '" + msix + "' -ForceUpdateFromAnyVersion; 'ok'", false);
                installed = null;
                Store.Log("lock screen install: " + added);
                return added == "ok" ? "Installed. Add Widgal 1-3 from the lock screen's widget settings." : "Not done: " + added;
            }
            catch (Exception e) { Store.Log("lock screen: " + e.Message); return "Not done: " + e.Message; }
            finally { try { foreach (var f in new[] { "Widgal.msix", "Widgal.cer", "result.txt" }) File.Delete(Path.Combine(dir, f)); Directory.Delete(dir); } catch { } }
        }

        // One Windows PowerShell command, hidden; its last line, or why it failed. Elevated: through the administrator's
        // approval, its answer passed back in a file since an elevated process's output cannot be read.
        static string Ps(string command, bool elevated, bool quiet = false)
        {
            string dir = Path.Combine(Store.Local, "lock"), result = Path.Combine(dir, "result.txt");
            Directory.CreateDirectory(dir);
            try { File.Delete(result); } catch { }
            string body = "$ErrorActionPreference='Stop'; $r = try { " + command + " } catch { 'failed: ' + $_.Exception.Message }; [IO.File]::WriteAllLines('" + result + "', [string[]]@($r | Select-Object -Last 1))";
            string encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes(body));
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                "-NoProfile -NonInteractive -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand " + encoded) { WindowStyle = ProcessWindowStyle.Hidden };
            if (elevated) { psi.UseShellExecute = true; psi.Verb = "runas"; }
            else { psi.UseShellExecute = false; psi.CreateNoWindow = true; }
            try { using (var p = Process.Start(psi)) p.WaitForExit(180000); }
            catch (System.ComponentModel.Win32Exception) { return ""; }
            string said = File.Exists(result) ? File.ReadAllText(result).Trim() : "";
            try { File.Delete(result); } catch { }
            return said;
        }
    }
}
