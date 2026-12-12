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

        // The alternative cores (iOS LibretroCore.Kind.alternateOptionDefaults, CoreChoice), built by
        // cores/build-core-alternates.sh with each one's PC speed-ups.
        // PlayStation (SwanStation). iPhone: the cached interpreter, no fastmem, the software renderer at 1x. PC: the x64
        // recompiler with the core's own LUT fastmem, the OpenGL renderer (the host's), 2x.
        ["swanstation_CPU_ExecutionMode"] = "Recompiler",
        ["swanstation_CPU_FastmemMode"] = "LUT",
        ["swanstation_GPU_Renderer"] = "OpenGL",
        ["swanstation_GPU_ResolutionScale"] = "2",
        // PlayStation (Beetle PSX HW). iPhone: OpenGL ES 3 without Lightrec, 1x. PC: OpenGL with Lightrec (the core's own
        // default is its interpreter), 2x.
        ["beetle_psx_hw_renderer"] = "hardware_gl",
        ["beetle_psx_hw_cpu_dynarec"] = "execute",
        ["beetle_psx_hw_internal_resolution"] = "2x",
        // DS (DeSmuME). iPhone: the interpreter. PC: the JIT. The screens stacked as melonDS draws them (Game settings'
        // screen order sets the layout), and the mouse on the bottom screen as the stylus (the libretro pointer, as a
        // finger on iPhone), with no cursor of the core's own. Four threads draw 3D.
        ["desmume_cpu_mode"] = "jit",
        ["desmume_screens_gap"] = "0",
        ["desmume_pointer_mouse"] = "enabled",
        ["desmume_pointer_type"] = "touch",
        ["desmume_num_cores"] = "4",
        // PC Engine (Geargrafx): a TV picture is 4:3 (the core's default is square pixels).
        ["geargrafx_aspect_ratio"] = "4:3 DAR",
        // Game Boy Advance (gpSP): the player's gba_bios.bin when it is in System files, otherwise gpSP's own free BIOS.
        // Its recompiler is on by default in this build.
        ["gpsp_bios"] = "auto",
        // Game Boy (SameBoy): Super Game Boy games start on the Super Game Boy, with their border and colours.
        ["sameboy_model"] = "Auto (SGB)",
        ["sameboy_border"] = "Super Game Boy only",
        // Saturn (Yabause): with no Saturn BIOS in System files it starts its built-in stand-in BIOS by itself.
        ["yabause_force_hle_bios"] = "disabled",

        // Arcade (MAME): games made for an upright screen are turned by MAME itself; its usual choice leaves that to the
        // host, which would show them lying on their side.
        ["mame_rotation_mode"] = "internal",
        // Home computers (iOS Computers.optionDefaults and secondSetOptionDefaults). Each core's keys are its own, so these
        // reach no other core. What a player would hit by accident is off: the cores' own on-screen keyboards, status
        // bars and hotkeys; tapes and disks start by themselves. Options that follow the game file are
        // Computers.FileOptions.
        // MSX (blueMSX): the machine follows the file: MSX2+ with the player's BIOS, otherwise C-BIOS for cartridges.
        ["bluemsx_msxtype"] = "Auto",
        // Commodore machines (VICE): keys type what the keyboard shows (symbolic); no vicerc from an earlier session, no
        // status bar; End (reset), F12 (status bar) and Select (VICE's keyboard) are off: Select is F1 and Start is
        // Return, which most games start with. Joystick in port 2. The machines stay PAL, so one set of ROMs runs every
        // game; the VIC-20 takes the memory expansion a program asks for.
        ["vice_keyboard_keymap"] = "symbolic",
        ["vice_read_vicerc"] = "disabled",
        ["vice_statusbar_startup"] = "disabled",
        ["vice_mapper_reset"] = "---",
        ["vice_mapper_statusbar"] = "---",
        ["vice_mapper_vkbd"] = "---",
        ["vice_mapper_select"] = "RETROK_F1",
        ["vice_mapper_start"] = "RETROK_RETURN",
        ["vice_floppy_write_protection"] = "disabled",
        ["vice_joyport"] = "2",
        ["vice_vic20_model"] = "VIC20 PAL",
        ["vice_vic20_memory_expansions"] = "auto",
        ["vice_c128_model"] = "C128 PAL",
        ["vice_plus4_model"] = "PLUS4 PAL",
        ["vice_pet_model"] = "8032",
        // Amiga (PUAE): disk writes go to a copy in the game's save folder, never into the game's own file. The mouse/
        // joystick toggle, the status bar and PUAE's own keyboard are off; Select is Escape and Start is Return.
        ["puae_floppy_write_redirect"] = "enabled",
        ["puae_use_whdload"] = "enabled",
        ["puae_mapper_mouse_toggle"] = "---",
        ["puae_mapper_statusbar"] = "---",
        ["puae_mapper_select"] = "RETROK_ESCAPE",
        ["puae_mapper_start"] = "RETROK_RETURN",
        ["puae_physicalmouse"] = "enabled",
        ["puae_statusbar_startup"] = "disabled",
        // DOS (DOSBox Pure): the mouse moves by relative steps; 3dfx Voodoo drawn in software on several threads, as on
        // iPhone; save states on; the pad mapped from DOSBox Pure's own database of games. A PC keeps the recompiler
        // (the core's own default).
        ["dosbox_pure_mouse_input"] = "virtual",
        ["dosbox_pure_voodoo_perf"] = "1",
        ["dosbox_pure_savestate"] = "on",
        ["dosbox_pure_auto_mapping"] = "true",
        // ZX Spectrum (Fuse): 128K tapes start on a 128K; no joystick or speed notices over the picture.
        ["fuse_auto_machine"] = "enabled",
        ["fuse_auto_load"] = "enabled",
        ["fuse_fast_load"] = "enabled",
        ["fuse_display_joystick_type"] = "disabled",
        ["fuse_display_emulation_speed"] = "disabled",
        // Amstrad CPC (Caprice32): the combo key and status bar are off; disks start by themselves.
        ["cap32_combokey"] = "disabled",
        ["cap32_statusbar"] = "disabled",
        ["cap32_autorun"] = "enabled",
        ["cap32_model"] = "6128",
        // Atari 8-bit (Atari800): the video standard is set (the core's own default isn't a valid choice); the keyboard
        // is polled.
        ["atari800_ntscpal"] = "NTSC",
        ["atari800_system"] = "130XE (128K)",
        ["atari800_keyboard"] = "poll",
        ["atari800_vkbd_enabled"] = "disabled",
        ["atari800_sioaccel"] = "enabled",
        ["atari800_cassboot"] = "enabled",
        // Atari ST (Hatari).
        ["hatari_vkbd"] = "disabled",
        ["hatari_machinetype"] = "st",
        ["hatari_floppy_write_protection"] = "off",
        ["hatari_patch_tos"] = "enabled",
        ["hatari_fastboot"] = "enabled",
        ["hatari_drive_leds"] = "disabled",
        // ZX81 (81).
        ["81_fast_load"] = "enabled",
        // Macintosh (Mini vMac).
        ["minivmac_kbdtype"] = "Callback",
        ["minivmac_Statusbar"] = "disabled",
        // PC-98 (Neko Project II Kai): F12 opens its own menu; the pad's Select stays the joystick's.
        ["np2kai_joynp2menu"] = "OFF",
        // Apple II (AppleWin).
        ["applewin_machine"] = "Apple //e (enhanced)",
        // BBC Micro (b2): discs start by themselves.
        ["b2_autoboot"] = "true",

        // Game engines (iOS Engines.optionDefaults). ScummVM: the mouse over the picture is ScummVM's pointer. The pad: A
        // left click, B right click, X ScummVM's game menu key (F5), Y Escape (skips cutscenes), Select skips a line of
        // dialogue (period), Start opens ScummVM's own menu (save, load, options), L F1, R Space.
        ["scummvm_pointer_device"] = "pointer",
        ["scummvm_mapper_a"] = "RETROKE_LEFT_BUTTON",
        ["scummvm_mapper_b"] = "RETROKE_RIGHT_BUTTON",
        ["scummvm_mapper_x"] = "RETROK_F5",
        ["scummvm_mapper_y"] = "RETROK_ESCAPE",
        ["scummvm_mapper_select"] = "RETROK_PERIOD",
        ["scummvm_mapper_start"] = "RETROKE_SCUMMVM_GUI",
        ["scummvm_mapper_l"] = "RETROK_F1",
        ["scummvm_mapper_r"] = "RETROK_SPACE",
        // Quake II (vitaQuake II and its mission packs): the software renderer, as on iPhone, whose build has only that
        // one. The Windows build also has OpenGL, which the player can choose in the game's core options.
        ["vitaquakeii_renderer"] = "software",
    };
}
