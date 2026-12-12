using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.InputSystem.Utilities;

namespace Characters.InputHandling
{
    /// <summary>
    /// The HID input report of PS3/PC-mode arcade sticks ("Rick STK PC PS3", VID 0x10C4 PID 0x82C0). Windows
    /// sees them as DirectInput devices, so the Input System makes a generic <see cref="Joystick"/> that no
    /// <c>&lt;Gamepad&gt;</c> binding matches. This layout turns them into a <see cref="Gamepad"/> instead.
    /// Byte 0 is the report ID slot, then 13 buttons, a 4-bit hat (8 = neutral) and four axes (X, Y, Z, Rz).
    /// Buttons follow the usual PS3 order: 1 Square, 2 Cross, 3 Circle, 4 Triangle, 5 L1, 6 R1, 7 L2, 8 R2,
    /// 9 Select, 10 Start, 11 L3, 12 R3.
    /// </summary>
    [StructLayout(LayoutKind.Explicit, Size = 8)]
    public struct PcPs3StickReport : IInputStateTypeInfo
    {
        public FourCC format => new FourCC('H', 'I', 'D');

        [FieldOffset(0)] public byte reportId;

        [InputControl(name = "buttonWest", displayName = "Square", bit = 0)]
        [InputControl(name = "buttonSouth", displayName = "Cross", bit = 1)]
        [InputControl(name = "buttonEast", displayName = "Circle", bit = 2)]
        [InputControl(name = "buttonNorth", displayName = "Triangle", bit = 3)]
        [InputControl(name = "leftShoulder", displayName = "L1", bit = 4)]
        [InputControl(name = "rightShoulder", displayName = "R1", bit = 5)]
        [InputControl(name = "leftTrigger", displayName = "L2", layout = "Button", format = "BIT", bit = 6)]
        [InputControl(name = "rightTrigger", displayName = "R2", layout = "Button", format = "BIT", bit = 7)]
        [FieldOffset(1)] public byte buttons1;

        [InputControl(name = "select", displayName = "Select", bit = 0)]
        [InputControl(name = "start", displayName = "Start", bit = 1)]
        [InputControl(name = "leftStickPress", displayName = "L3", bit = 2)]
        [InputControl(name = "rightStickPress", displayName = "R3", bit = 3)]
        [FieldOffset(2)] public byte buttons2;

        [InputControl(name = "dpad", format = "BIT", layout = "Dpad", sizeInBits = 4, defaultState = 8)]
        [InputControl(name = "dpad/up", format = "BIT", layout = "DiscreteButton", bit = 0, sizeInBits = 4,
            parameters = "minValue=7,maxValue=1,nullValue=8,wrapAtValue=7")]
        [InputControl(name = "dpad/right", format = "BIT", layout = "DiscreteButton", bit = 0, sizeInBits = 4,
            parameters = "minValue=1,maxValue=3")]
        [InputControl(name = "dpad/down", format = "BIT", layout = "DiscreteButton", bit = 0, sizeInBits = 4,
            parameters = "minValue=3,maxValue=5")]
        [InputControl(name = "dpad/left", format = "BIT", layout = "DiscreteButton", bit = 0, sizeInBits = 4,
            parameters = "minValue=5,maxValue=7")]
        [FieldOffset(3)] public byte hat;

        private const string Axis = "normalize,normalizeMin=0,normalizeMax=1,normalizeZero=0.5";
        private const string Neg = Axis + ",clamp=1,clampMin=-1,clampMax=0,invert";
        private const string Pos = Axis + ",clamp=1,clampMin=0,clampMax=1";

        [InputControl(name = "leftStick", layout = "Stick", format = "VC2B")]
        [InputControl(name = "leftStick/x", offset = 0, format = "BYTE", parameters = Axis, defaultState = 128)]
        [InputControl(name = "leftStick/left", offset = 0, format = "BYTE", parameters = Neg)]
        [InputControl(name = "leftStick/right", offset = 0, format = "BYTE", parameters = Pos)]
        [InputControl(name = "leftStick/y", offset = 1, format = "BYTE", parameters = "invert," + Axis, defaultState = 128)]
        [InputControl(name = "leftStick/up", offset = 1, format = "BYTE", parameters = Neg)]
        [InputControl(name = "leftStick/down", offset = 1, format = "BYTE", parameters = Pos + ",invert=false")]
        [FieldOffset(4)] public byte x;
        [FieldOffset(5)] public byte y;

        [InputControl(name = "rightStick", layout = "Stick", format = "VC2B")]
        [InputControl(name = "rightStick/x", offset = 0, format = "BYTE", parameters = Axis, defaultState = 128)]
        [InputControl(name = "rightStick/left", offset = 0, format = "BYTE", parameters = Neg)]
        [InputControl(name = "rightStick/right", offset = 0, format = "BYTE", parameters = Pos)]
        [InputControl(name = "rightStick/y", offset = 1, format = "BYTE", parameters = "invert," + Axis, defaultState = 128)]
        [InputControl(name = "rightStick/up", offset = 1, format = "BYTE", parameters = Neg)]
        [InputControl(name = "rightStick/down", offset = 1, format = "BYTE", parameters = Pos + ",invert=false")]
        [FieldOffset(6)] public byte z;
        [FieldOffset(7)] public byte rz;
    }

    /// <summary>A PS3/PC-mode arcade stick read as a <see cref="Gamepad"/> (see <see cref="PcPs3StickReport"/>).</summary>
    [InputControlLayout(stateType = typeof(PcPs3StickReport), displayName = "Arcade Stick (PC/PS3)")]
#if UNITY_EDITOR
    [UnityEditor.InitializeOnLoad]
#endif
    public class PcPs3Stick : Gamepad
    {
        static PcPs3Stick() => Register();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Register()
        {
            InputSystem.RegisterLayout<PcPs3Stick>(matches: new InputDeviceMatcher()
                .WithInterface("HID")
                .WithCapability("vendorId", 0x10C4)
                .WithCapability("productId", 0x82C0));
        }
    }
}
