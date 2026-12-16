using System.Runtime.InteropServices;
using System.Windows.Input;

namespace CyberCenterDashboard;

internal static class RemoteKey
{
    internal static int Translate(Key key)
    {
        if (key is >= Key.A and <= Key.Z)
            return 'a' + (key - Key.A);
        if (key is >= Key.D0 and <= Key.D9)
            return '0' + (key - Key.D0);
        if (key is >= Key.NumPad0 and <= Key.NumPad9)
            return 0xffb0 + (key - Key.NumPad0);
        if (key is >= Key.F1 and <= Key.F24)
            return 0xffbe + (key - Key.F1);

        return key switch
        {
            Key.Back => 0xff08,
            Key.Tab => 0xff09,
            Key.Enter => 0xff0d,
            Key.Pause => 0xff13,
            Key.Scroll => 0xff14,
            Key.Home => 0xff50,
            Key.Left => 0xff51,
            Key.Up => 0xff52,
            Key.Right => 0xff53,
            Key.Down => 0xff54,
            Key.PageUp => 0xff55,
            Key.PageDown => 0xff56,
            Key.End => 0xff57,
            Key.PrintScreen => 0xff61,
            Key.Insert => 0xff63,
            Key.Apps => 0xff67,
            Key.NumLock => 0xff7f,
            Key.Multiply => 0xffaa,
            Key.Add => 0xffab,
            Key.Subtract => 0xffad,
            Key.Decimal => 0xffae,
            Key.Divide => 0xffaf,
            Key.LeftShift => 0xffe1,
            Key.RightShift => 0xffe2,
            Key.LeftCtrl => 0xffe3,
            Key.RightCtrl => 0xffe4,
            Key.CapsLock => 0xffe5,
            Key.LeftAlt => 0xffe9,
            Key.RightAlt => 0xffea,
            Key.LWin => 0xffeb,
            Key.RWin => 0xffec,
            Key.Delete => 0xffff,
            _ => TranslateCharacter(key)
        };
    }

    private static int TranslateCharacter(Key key)
    {
        var value = (int)(MapVirtualKey((uint)KeyInterop.VirtualKeyFromKey(key), 2) & 0xffff);
        return value switch
        {
            < 32 => 0,
            <= 255 => value,
            _ => 0x01000000 | value
        };
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint virtualKey, uint mapType);
}
