using System.Runtime.InteropServices;
using System.Windows.Media;

namespace SkrinshoterClone.Services;

/// <summary>Системный выбор цвета без System.Windows.Forms.</summary>
public static class ColorPicker
{
    private const int CC_RGBINIT = 0x00000001;
    private const int CC_FULLOPEN = 0x00000002;

    private static readonly int[] CustomColors = new int[16];

    public static Color? Show(IntPtr owner, Color initial)
    {
        var customHandle = GCHandle.Alloc(CustomColors, GCHandleType.Pinned);
        try
        {
            var data = new CHOOSECOLOR
            {
                lStructSize = Marshal.SizeOf<CHOOSECOLOR>(),
                hwndOwner = owner,
                rgbResult = ToColorRef(initial),
                lpCustColors = customHandle.AddrOfPinnedObject(),
                Flags = CC_RGBINIT | CC_FULLOPEN
            };

            return ChooseColor(ref data) ? FromColorRef(data.rgbResult) : null;
        }
        finally
        {
            customHandle.Free();
        }
    }

    private static int ToColorRef(Color color) => color.R | (color.G << 8) | (color.B << 16);

    private static Color FromColorRef(int value) =>
        Color.FromRgb((byte)(value & 0xFF), (byte)((value >> 8) & 0xFF), (byte)((value >> 16) & 0xFF));

    [StructLayout(LayoutKind.Sequential)]
    private struct CHOOSECOLOR
    {
        public int lStructSize;
        public IntPtr hwndOwner;
        public IntPtr hInstance;
        public int rgbResult;
        public IntPtr lpCustColors;
        public int Flags;
        public IntPtr lCustData;
        public IntPtr lpfnHook;
        public IntPtr lpTemplateName;
    }

    [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ChooseColor(ref CHOOSECOLOR param);
}
