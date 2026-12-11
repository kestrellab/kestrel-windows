using Microsoft.Win32;

namespace Kestrel.Emulation;

/// Xenia's one-time notice: Xenia keeps whether it was acknowledged in bit 0 of HKCU\SOFTWARE\Xenia\XEFLAGS and shows
/// a message box until it is. Kestrel Lab asks the player itself and sets that bit, so Xenia opens straight into the game.
public static class XeniaNotice
{
    private const string Key = @"SOFTWARE\Xenia";
    private const ulong DisclaimerAcknowledged = 1;

    public static bool Acknowledged
    {
        get
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(Key);
                return key?.GetValue("XEFLAGS") is long flags && ((ulong)flags & DisclaimerAcknowledged) != 0;
            }
            catch (Exception) { return false; }
        }
    }

    public static void Acknowledge()
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            var flags = key.GetValue("XEFLAGS") is long old ? (ulong)old : 0;
            key.SetValue("XEFLAGS", (long)(flags | DisclaimerAcknowledged), RegistryValueKind.QWord);
        }
        catch (Exception error) { Models.Log.Write("xenia notice: " + error.Message); }
    }
}
