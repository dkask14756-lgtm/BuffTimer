using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace BuffTimer
{
    /// <summary>
    /// 게임이 포커스를 가진 상태에서도 동작하는 전역 단축키.
    /// Windows의 RegisterHotKey만 사용하며 게임에는 아무것도 하지 않는다.
    /// </summary>
    public sealed class GlobalHotKeys : IDisposable
    {
        public const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_NOREPEAT = 0x4000;
        private const int WM_HOTKEY = 0x0312;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        private readonly HwndSource _source;
        private readonly Dictionary<int, Action> _actions = new Dictionary<int, Action>();
        private int _nextId = 1;

        public List<string> Failed { get; private set; }

        public GlobalHotKeys(IntPtr hwnd)
        {
            Failed = new List<string>();
            _source = HwndSource.FromHwnd(hwnd);
            _source.AddHook(WndProc);
        }

        public void Add(uint modifiers, uint virtualKey, string name, Action action)
        {
            int id = _nextId++;
            if (RegisterHotKey(_source.Handle, id, modifiers | MOD_NOREPEAT, virtualKey))
                _actions[id] = action;
            else
                Failed.Add(name);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            Action a;
            if (msg == WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out a))
            {
                a();
                handled = true;
            }
            return IntPtr.Zero;
        }

        public void Dispose()
        {
            foreach (var id in _actions.Keys) UnregisterHotKey(_source.Handle, id);
            _actions.Clear();
            _source.RemoveHook(WndProc);
        }
    }
}
