namespace Kestrel.Emulation;

/// Option values Kestrel Lab sets unless the player has chosen otherwise (iOS LibretroCore.Kind.optionDefaults),
/// changed where a PC can do better: recompilers on, higher internal resolutions.
public static class CoreOptions
{
    public static readonly Dictionary<string, string> Defaults = new()
    {
        // Dreamcast (Flycast). iPhone: 640x480; a PC GPU renders at twice that without effort.
        ["reicast_internal_resolution"] = "1280x960",
        ["reicast_device_port1_slot1"] = "VMU",
        ["reicast_per_content_vmus"] = "All VMUs",
        // PlayStation: the player's own BIOS when present, the built-in HLE BIOS otherwise.
        ["pcsx_rearmed_bios"] = "auto",
        // DS: as on iPhone, both screens stacked; the mouse is the stylus (the libretro pointer, as a finger on iPhone).
        ["melonds_console_mode"] = "DS",
        ["melonds_touch_mode"] = "Touch",
        ["melonds_screen_layout"] = "Top/Bottom",
        ["melonds_use_fw_settings"] = "disabled",
        // N64. iPhone: cached interpreter, 320x240. PC: the recompiler and 640x480. The threaded renderer needs a
        // second shared GL context, so it stays off until the host offers one.
        ["mupen64plus-cpucore"] = "dynamic_recompiler",
        ["mupen64plus-rsp-plugin"] = "hle",
        ["mupen64plus-rdp-plugin"] = "gliden64",
        ["mupen64plus-ThreadedRenderer"] = "False",
        ["mupen64plus-43screensize"] = "640x480",
        ["mupen64plus-alt-map"] = "True",
        // PSP. iPhone: the IR interpreter and Vulkan. PC: the x86-64 JIT, OpenGL (the host's renderer), 3x.
        ["ppsspp_cpu_core"] = "JIT",
        ["ppsspp_backend"] = "opengl",
        ["ppsspp_internal_resolution"] = "1440x816",
        ["ppsspp_fast_memory"] = "enabled",
        ["ppsspp_frameskip"] = "Off",
        // GameCube and Wii. iPhone: the cached interpreter on one thread, no fastmem, native resolution. PC: the JIT,
        // fastmem, CPU and GPU on their own threads, 2x. The Wii pointer follows the mouse (libretro pointer, "2").
        ["dolphin_cpu_core"] = "1",
        ["dolphin_fastmem"] = "enabled",
        ["dolphin_dsp_hle"] = "enabled",
        ["dolphin_renderer"] = "Hardware",
        ["dolphin_efb_scale"] = "2",
        ["dolphin_osd_enabled"] = "disabled",
        ["dolphin_main_cpu_thread"] = "enabled",
        ["dolphin_ir_mode"] = "2",
        ["dolphin_ir_pitch"] = "35",
        // Immediate XFB stays off (Dolphin's default): it shows each XFB copy as it is made, and "Are You Smarter Than a
        // 5th Grader" makes partial ones, so every frame was one line smeared over the screen. Off, it runs at 58-60 fps.
        ["dolphin_immediate_xfb"] = "disabled",
        // PlayStation 2 (Play!): 2x on a PC.
        ["play_res_multi"] = "2x",
        ["play_presentation_mode"] = "Fit Screen",
        // PlayStation 2 (PCSX2, with the player's BIOS). iPhone (ARMSX2): the interpreter, Vulkan, 1x. PC: the
        // recompilers (the core's default), OpenGL (the host's renderer), 2x, straight into the game.
        ["pcsx2_renderer"] = "OpenGL",
        ["pcsx2_upscale_multiplier"] = "2x",
        ["pcsx2_fastboot"] = "enabled",
        // 3DS. iPhone: interpreter, Vulkan on Metal, 1x. PC: the JIT (the core's default), OpenGL, 2x.
        ["citra_graphics_api"] = "OpenGL",
        ["citra_resolution_factor"] = "2",
        ["citra_layout_option"] = "default",
        ["citra_large_screen_proportion"] = "2.00",
        ["citra_use_disk_shader_cache"] = "enabled",
        ["citra_analog_function"] = "c_stick",
    };
}
