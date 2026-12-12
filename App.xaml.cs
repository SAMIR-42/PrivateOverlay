using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Timers;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Text;
using System.IO;
using System.Windows;

namespace Windows.Storage.Service
{
    public partial class App : System.Windows.Application
    {
        private MainWindow? _mainWindow;
        private System.Timers.Timer? _licenseTimer;
        private System.Timers.Timer? _lifetimeTimer;
        private DateTime _startUtc;

        [DllImport("kernel32.dll")]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll")]
        private static extern bool FreeConsole();

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);

            // Allocate a console for license entry and status messages
            AllocConsole();

            try
            {
                Console.WriteLine("Initializing application authorization...");

                // ensure we have a MachineGuid-based HWID before attempting init/license
                if (!Login.KeyAuthApp.HasHwid)
                {
                    Console.WriteLine("Error: Unable to compute stable MachineGuid HWID on this machine.");
                    Console.WriteLine("Press any key to exit...");
                    Console.ReadKey(true);
                    Environment.Exit(0);
                    return;
                }

                // First init: must succeed before any license() calls
                Login.KeyAuthApp.init();
                if (!Login.KeyAuthApp.response.success)
                {
                    Console.WriteLine("Status: " + Login.KeyAuthApp.response.message);
                    Console.WriteLine("Press any key to exit...");
                    Console.ReadKey(true);
                    Environment.Exit(0);
                    return;
                }

                // saved-key location
                string savedKeyPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrivateOverlay", "license.dat");
                bool savedFound = File.Exists(savedKeyPath);
                string? savedKey = null;

                if (savedFound)
                {
                    try
                    {
                        var enc = File.ReadAllBytes(savedKeyPath);
                        var dec = ProtectedData.Unprotect(enc, null, DataProtectionScope.CurrentUser);
                        savedKey = Encoding.UTF8.GetString(dec);
                    }
                    catch
                    {
                        // unable to read saved key; treat as not found
                        savedFound = false;
                        savedKey = null;
                    }
                }

                if (api.DebugMode)
                {
                    try
                    {
                        Console.WriteLine($"[DEBUG] HWID(12)={Login.KeyAuthApp.GetHwidPrefix(12)} SavedKeyFound={savedFound} SavedKeyLast6={(savedKey!=null? (savedKey.Length>6? savedKey.Substring(savedKey.Length-6): savedKey): "(none)")} SessionPresent={!string.IsNullOrEmpty(Login.KeyAuthApp.sessionid)}");
                    }
                    catch { }
                }

                if (savedFound && !string.IsNullOrEmpty(savedKey))
                {
                    // attempt license with saved key
                    Login.KeyAuthApp.license(savedKey);
                    if (Login.KeyAuthApp.response.success)
                    {
                        Console.WriteLine("License valid. Launching application...");
                        Thread.Sleep(500);
                    }
                    else
                    {
                        string msg = Login.KeyAuthApp.response.message ?? string.Empty;
                        string lower = msg.ToLowerInvariant();

                        // network/request errors -> do NOT delete saved file; exit
                        if (lower.StartsWith("request failed") || lower.Contains("invalid json response") )
                        {
                            Console.WriteLine("Status: " + msg);
                            Console.WriteLine("Press any key to exit...");
                            Console.ReadKey(true);
                            Environment.Exit(0);
                            return;
                        }

                        // HWID mismatch -> do NOT delete saved file; print message and short hwid then exit
                        if (lower.Contains("hwid") && (lower.Contains("match") || lower.Contains("mismatch") || lower.Contains("doesn't")))
                        {
                            Console.WriteLine("Status: " + msg);
                            Console.WriteLine("HWID: " + Login.KeyAuthApp.GetHwidPrefix(8));
                            Console.WriteLine("Press any key to exit...");
                            Console.ReadKey(true);
                            Environment.Exit(0);
                            return;
                        }

                        // definitive rejects: invalid/expired/deleted/banned/paused/subscription expired -> delete saved, re-init, prompt
                        if (lower.Contains("invalid") || lower.Contains("expired") || lower.Contains("deleted") || lower.Contains("banned") || lower.Contains("paused") || lower.Contains("subscription expired") || lower.Contains("no subscription"))
                        {
                            try { File.Delete(savedKeyPath); } catch { }

                            // re-init for fresh session before prompting
                            Login.KeyAuthApp.init();
                            if (!Login.KeyAuthApp.response.success)
                            {
                                Console.WriteLine("Status: " + Login.KeyAuthApp.response.message);
                                Console.WriteLine("Press any key to exit...");
                                Console.ReadKey(true);
                                Environment.Exit(0);
                                return;
                            }

                            // mark saved key state cleared so we prompt for a new key
                            savedFound = false;
                            savedKey = null;
                            // fall through to prompt for new key
                        }
                        else
                        {
                            // Unknown failure - do not delete saved key
                            Console.WriteLine("Status: " + msg);
                            Console.WriteLine("Press any key to exit...");
                            Console.ReadKey(true);
                            Environment.Exit(0);
                            return;
                        }
                    }
                }

                // If no saved valid key (either not found or deleted above), prompt user for a new key
                if (!savedFound || string.IsNullOrEmpty(savedKey) || !Login.KeyAuthApp.response.success)
                {
                    Console.Write("Enter license: ");
                    string? key = Console.ReadLine();
                    if (string.IsNullOrWhiteSpace(key))
                    {
                        Console.WriteLine("No license entered. Exiting.");
                        Console.WriteLine("Press any key to exit...");
                        Console.ReadKey(true);
                        Environment.Exit(0);
                        return;
                    }

                    // ensure fresh session before attempting license
                    Login.KeyAuthApp.init();
                    if (!Login.KeyAuthApp.response.success)
                    {
                        Console.WriteLine("Status: " + Login.KeyAuthApp.response.message);
                        Console.WriteLine("Press any key to exit...");
                        Console.ReadKey(true);
                        Environment.Exit(0);
                        return;
                    }

                    Login.KeyAuthApp.license(key.Trim());
                    if (!Login.KeyAuthApp.response.success)
                    {
                        Console.WriteLine("Status: " + Login.KeyAuthApp.response.message);
                        // debug prints
                        if (api.DebugMode)
                        {
                            Console.WriteLine($"[DEBUG] HWID(12)={Login.KeyAuthApp.GetHwidPrefix(12)} SessionPresent={!string.IsNullOrEmpty(Login.KeyAuthApp.sessionid)}");
                        }
                        Console.WriteLine("Press any key to exit...");
                        Console.ReadKey(true);
                        Environment.Exit(0);
                        return;
                    }

                    // success: save key encrypted for future launches
                    try
                    {
                        var folder = Path.GetDirectoryName(savedKeyPath);
                        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                        var bytes = Encoding.UTF8.GetBytes(key.Trim());
                        var enc = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
                        File.WriteAllBytes(savedKeyPath, enc);
                    }
                    catch
                    {
                        // don't fail startup if saving fails; continue
                    }

                    Console.WriteLine("License valid. Launching application...");
                    Thread.Sleep(500);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Authorization error: " + ex.Message);
                Console.WriteLine("Press any key to exit...");
                Console.ReadKey(true);
                Environment.Exit(0);
                return;
            }
            finally
            {
                // Free the console before showing the WPF UI
                FreeConsole();
            }

            _mainWindow = new MainWindow();
            _mainWindow.Show();

            // No stored-key background validation; always prompt for license on startup.

            // Start periodic license/session validation every 5 minutes
            try
            {
                _licenseTimer = new System.Timers.Timer(TimeSpan.FromMinutes(5).TotalMilliseconds);
                _licenseTimer.AutoReset = true;
                _licenseTimer.Elapsed += (s, evt) =>
                {
                    try
                    {
                        // perform session check
                        Login.KeyAuthApp.check();
                        if (!Login.KeyAuthApp.response.success)
                        {
                            // If invalid or expired, close app immediately on UI thread
                            Application.Current.Dispatcher.Invoke(() =>
                            {
                                try { Application.Current.Shutdown(); }
                                catch { Environment.Exit(0); }
                            });
                        }
                    }
                    catch
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            try { Application.Current.Shutdown(); }
                            catch { Environment.Exit(0); }
                        });
                    }
                };
                _licenseTimer.Start();
            }
            catch
            {
                // ignore timer startup failures - do not affect main app
            }

            // Start lifetime enforcement: for testing set to 2 minutes
            try
            {
                _startUtc = DateTime.UtcNow;
                // check every 10 seconds so test closes quickly
                _lifetimeTimer = new System.Timers.Timer(TimeSpan.FromSeconds(10).TotalMilliseconds);
                _lifetimeTimer.AutoReset = true;
                _lifetimeTimer.Elapsed += (s, evt) =>
                {
                    try
                    {
                        if (DateTime.UtcNow - _startUtc >= TimeSpan.FromHours(12))
                        {
                            Application.Current.Dispatcher.Invoke(() =>
                            {
                                try { Application.Current.Shutdown(); }
                                catch { Environment.Exit(0); }
                            });
                        }
                    }
                    catch
                    {
                        // on error, attempt to shutdown to be safe
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            try { Application.Current.Shutdown(); }
                            catch { Environment.Exit(0); }
                        });
                    }
                };
                _lifetimeTimer.Start();

                // also listen for resume from sleep so we can enforce wall-clock time
                SystemEvents.PowerModeChanged += OnPowerModeChanged;
            }
            catch
            {
                // ignore
            }
        }

        private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Resume)
            {
                try
                {
                    if (DateTime.UtcNow - _startUtc >= TimeSpan.FromHours(12))
                    {
                        Application.Current.Dispatcher.Invoke(() =>
                        {
                            try { Application.Current.Shutdown(); }
                            catch { Environment.Exit(0); }
                        });
                    }
                }
                catch
                {
                    try { Application.Current.Shutdown(); } catch { Environment.Exit(0); }
                }
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            // stop and dispose timer if running
            try
            {
                if (_licenseTimer != null)
                {
                    _licenseTimer.Stop();
                    _licenseTimer.Dispose();
                    _licenseTimer = null;
                }
            }
            catch { }

            try
            {
                if (_lifetimeTimer != null)
                {
                    _lifetimeTimer.Stop();
                    _lifetimeTimer.Dispose();
                    _lifetimeTimer = null;
                }
            }
            catch { }

            try
            {
                SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            }
            catch { }

            base.OnExit(e);
        }

    }
}
