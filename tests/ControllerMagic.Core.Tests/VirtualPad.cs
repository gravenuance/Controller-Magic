using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using SDL;
using static SDL.SDL3;

namespace ControllerMagic.Tests;

// A DualSense that exists only inside SDL: the real native library lists, opens and reads it, and
// what the app sends to its lights is recorded here.
internal sealed unsafe class VirtualPad : IDisposable
{
    // SDL is process-wide, so every test class that starts it joins this collection, which runs one test at a time.
    public const string SdlCollection = "SDL";

    private const ushort SonyVendorId = 0x054C;
    private const ushort DualSenseProductId = 0x0CE6;
    private const int PlayerLightsOffset = 43;
    private const byte PlayerLightBits = 0x1F;

    private readonly SDL_JoystickID _id;
    private GCHandle _self;
    private bool _unplugged;

    // The reader must have initialised SDL first.
    public VirtualPad()
    {
        _self = GCHandle.Alloc(this);
        SDL_VirtualJoystickDesc desc = default;
        desc.version = (uint)sizeof(SDL_VirtualJoystickDesc);
        desc.type = (ushort)SDL_JoystickType.SDL_JOYSTICK_TYPE_GAMEPAD;
        desc.vendor_id = SonyVendorId;
        desc.product_id = DualSenseProductId;
        desc.naxes = (ushort)SDL_GamepadAxis.SDL_GAMEPAD_AXIS_COUNT;
        desc.nbuttons = (ushort)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_COUNT;
        desc.userdata = GCHandle.ToIntPtr(_self);
        desc.SetLED = &OnSetLed;
        desc.SendEffect = &OnSendEffect;

        _id = SDL_AttachVirtualJoystick(&desc);
        if (_id == 0)
            throw new InvalidOperationException($"No virtual pad: {SDL_GetError()}");
    }

    // Pads plugged into the machine running the tests stay out of them. Call before SDL starts.
    public static void IgnoreRealPads()
    {
        SDL_SetHint(SDL_HINT_XINPUT_ENABLED, "0");
        SDL_SetHint(SDL_HINT_JOYSTICK_HIDAPI, "0");
        SDL_SetHint(SDL_HINT_JOYSTICK_DIRECTINPUT, "0");
    }

    public List<Color> LightbarColors { get; } = [];

    public List<byte> PlayerLightMasks { get; } = [];

    // Takes effect at the reader's next PumpEvents.
    public void PressSouth()
    {
        const int south = (int)SDL_GamepadButton.SDL_GAMEPAD_BUTTON_SOUTH;
        if (!SDL_SetJoystickVirtualButton(SDL_GetJoystickFromID(_id), south, true))
            throw new InvalidOperationException($"No virtual press: {SDL_GetError()}");
    }

    public void Unplug()
    {
        if (_unplugged)
            return;

        _unplugged = true;
        SDL_DetachVirtualJoystick(_id);
    }

    public void Dispose()
    {
        Unplug();
        _self.Free();
    }

    private static VirtualPad From(IntPtr userdata) =>
        GCHandle.FromIntPtr(userdata).Target as VirtualPad ?? throw new InvalidOperationException("Not a virtual pad.");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static SDLBool OnSetLed(IntPtr userdata, byte red, byte green, byte blue)
    {
        From(userdata).LightbarColors.Add(Color.FromArgb(red, green, blue));
        return true;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static SDLBool OnSendEffect(IntPtr userdata, IntPtr data, int size)
    {
        From(userdata).PlayerLightMasks.Add((byte)(((byte*)data)[PlayerLightsOffset] & PlayerLightBits));
        return true;
    }
}
