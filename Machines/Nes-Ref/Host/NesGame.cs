using System.Diagnostics;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Buttons = NesRef.Core.Buttons;
using XnaButtons = Microsoft.Xna.Framework.Input.Buttons;

namespace NesRef.Host;

// MonoGame front end: video, audio, input and ROM loading.
public sealed class NesGame : Game
{
    const int Scale = 3;
    const double NtscFrameRate = 60.0988;
    const int AudioBuffersAhead = 3;

    readonly GraphicsDeviceManager _graphics;
    SpriteBatch _spriteBatch = null!;
    Texture2D _screen = null!;
    Texture2D _pixel = null!;
    DynamicSoundEffectInstance? _sound;
    readonly short[] _sampleScratch = new short[8192];

    NesConsole? _nes;
    string? _romPath;
    string _status = "Drop a .nes file onto the window";

    // TVs hid roughly the top and bottom 8 lines, and games leave scroll garbage there.
    const int OverscanLines = 8;
    bool _showOverscan;

    bool _paused;
    KeyboardState _prevKeys;
    GamePadState _prevPad;
    double _timeAccumulator;
    readonly Stopwatch _fpsWatch = Stopwatch.StartNew();
    int _framesThisSecond;
    double _fps;

    public NesGame(string? romPath, bool showOverscan = false)
    {
        _romPath = romPath;
        _showOverscan = showOverscan;
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = Ppu.Width * Scale,
            PreferredBackBufferHeight = Ppu.Height * Scale,
            SynchronizeWithVerticalRetrace = true,
        };
        IsFixedTimeStep = false;
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "NES-Ref";
    }

    protected override void Initialize()
    {
        Window.FileDrop += (_, e) =>
        {
            string? file = e.Files.FirstOrDefault(f => f.EndsWith(".nes", StringComparison.OrdinalIgnoreCase))
                ?? e.Files.FirstOrDefault();
            if (file != null)
                LoadRom(file);
        };
        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _screen = new Texture2D(GraphicsDevice, Ppu.Width, Ppu.Height, false, SurfaceFormat.Color);
        _pixel = new Texture2D(GraphicsDevice, 1, 1);
        _pixel.SetData([Color.White]);

        try
        {
            _sound = new DynamicSoundEffectInstance(Apu.SampleRate, AudioChannels.Mono);
            _sound.Play();
        }
        catch (Exception ex)
        {
            // No audio device: fall back to wall-clock pacing.
            _sound = null;
            Debug.WriteLine($"Audio disabled: {ex.Message}");
        }

        if (_romPath != null)
            LoadRom(_romPath);
        UpdateTitle();
    }

    protected override void UnloadContent()
    {
        SaveBattery();
        _sound?.Dispose();
        base.UnloadContent();
    }

    // ---------------------------------------------------------------- ROM handling

    void LoadRom(string path)
    {
        SaveBattery();
        try
        {
            var cart = Cartridge.Load(path);
            var nes = new NesConsole(cart);
            nes.LoadBattery(SavePath(path));
            _nes = nes;
            _romPath = path;
            _paused = false;
            _status = $"{Path.GetFileNameWithoutExtension(path)} [{nes.Mapper.Name}]";
        }
        catch (Exception ex)
        {
            _status = $"Cannot load {Path.GetFileName(path)}: {ex.Message}";
        }
        UpdateTitle();
    }

    void SaveBattery()
    {
        if (_nes != null && _romPath != null)
        {
            try { _nes.SaveBattery(SavePath(_romPath)); }
            catch (IOException) { }
        }
    }

    static string SavePath(string romPath) => Path.ChangeExtension(romPath, ".sav");

    // ---------------------------------------------------------------- update

    protected override void Update(GameTime gameTime)
    {
        var keys = Keyboard.GetState();
        var pad1 = GamePad.GetState(PlayerIndex.One);
        HandleHotkeys(keys, pad1);

        if (_nes != null)
        {
            _nes.Bus.Pad1.State = ReadPlayer1(keys, pad1);
            _nes.Bus.Pad2.State = ReadPad(GamePad.GetState(PlayerIndex.Two));

            if (!_paused)
                RunEmulation(gameTime, keys.IsKeyDown(Keys.Tab));
        }

        _prevKeys = keys;
        _prevPad = pad1;

        if (_fpsWatch.Elapsed.TotalSeconds >= 1)
        {
            _fps = _framesThisSecond / _fpsWatch.Elapsed.TotalSeconds;
            _framesThisSecond = 0;
            _fpsWatch.Restart();
            UpdateTitle();
        }

        base.Update(gameTime);
    }

    void RunEmulation(GameTime gameTime, bool fastForward)
    {
        if (fastForward)
        {
            for (int i = 0; i < 4; i++)
                RunFrame(submitAudio: i == 0);
            return;
        }

        if (_sound != null)
        {
            // Audio is the master clock: keep a few frames of samples queued.
            int guard = 0;
            while (_sound.PendingBufferCount < AudioBuffersAhead && guard++ < 4)
                RunFrame(submitAudio: true);
            return;
        }

        _timeAccumulator += gameTime.ElapsedGameTime.TotalSeconds;
        _timeAccumulator = Math.Min(_timeAccumulator, 0.1);
        while (_timeAccumulator >= 1.0 / NtscFrameRate)
        {
            _timeAccumulator -= 1.0 / NtscFrameRate;
            RunFrame(submitAudio: false);
        }
    }

    void RunFrame(bool submitAudio)
    {
        if (_nes == null)
            return;

        try
        {
            _nes.RunFrame();
        }
        catch (Exception ex)
        {
            _paused = true;
            _status = $"Emulation error: {ex.Message}";
            UpdateTitle();
            return;
        }

        _framesThisSecond++;

        int count = _nes.Apu.DrainSamples(_sampleScratch);
        if (submitAudio && _sound != null && count > 0)
        {
            var bytes = new byte[count * 2];
            Buffer.BlockCopy(_sampleScratch, 0, bytes, 0, bytes.Length);
            _sound.SubmitBuffer(bytes);
        }
    }

    void HandleHotkeys(KeyboardState keys, GamePadState pad)
    {
        bool Pressed(Keys k) => keys.IsKeyDown(k) && !_prevKeys.IsKeyDown(k);

        if (Pressed(Keys.Escape))
            Exit();

        bool alt = keys.IsKeyDown(Keys.LeftAlt) || keys.IsKeyDown(Keys.RightAlt);
        if (Pressed(Keys.F4))
            _showOverscan = !_showOverscan;

        if (Pressed(Keys.F11) || (alt && Pressed(Keys.Enter)))
        {
            _graphics.ToggleFullScreen();
            return;
        }

        if (_nes == null)
            return;

        if (Pressed(Keys.P) || Pressed(Keys.Pause))
        {
            _paused = !_paused;
            UpdateTitle();
        }

        if (Pressed(Keys.F2))
            _nes.Reset();

        if (Pressed(Keys.F3))
            _nes.PowerOn();

        if (_paused && Pressed(Keys.OemPeriod))
            RunFrame(submitAudio: false);
    }

    static Buttons ReadPlayer1(KeyboardState k, GamePadState pad)
    {
        Buttons b = ReadPad(pad);
        if (k.IsKeyDown(Keys.X)) b |= Buttons.A;
        if (k.IsKeyDown(Keys.Z)) b |= Buttons.B;
        if (k.IsKeyDown(Keys.RightShift) || k.IsKeyDown(Keys.Space)) b |= Buttons.Select;
        if (k.IsKeyDown(Keys.Enter) && !k.IsKeyDown(Keys.LeftAlt) && !k.IsKeyDown(Keys.RightAlt)) b |= Buttons.Start;
        if (k.IsKeyDown(Keys.Up)) b |= Buttons.Up;
        if (k.IsKeyDown(Keys.Down)) b |= Buttons.Down;
        if (k.IsKeyDown(Keys.Left)) b |= Buttons.Left;
        if (k.IsKeyDown(Keys.Right)) b |= Buttons.Right;
        return SanitizeDpad(b);
    }

    static Buttons ReadPad(GamePadState p)
    {
        if (!p.IsConnected)
            return Buttons.None;

        Buttons b = Buttons.None;
        // Face buttons follow the NES layout: right = A, left/bottom = B.
        if (p.IsButtonDown(XnaButtons.B) || p.IsButtonDown(XnaButtons.Y)) b |= Buttons.A;
        if (p.IsButtonDown(XnaButtons.A) || p.IsButtonDown(XnaButtons.X)) b |= Buttons.B;
        if (p.IsButtonDown(XnaButtons.Back)) b |= Buttons.Select;
        if (p.IsButtonDown(XnaButtons.Start)) b |= Buttons.Start;

        const float dead = 0.5f;
        var stick = p.ThumbSticks.Left;
        if (p.DPad.Up == ButtonState.Pressed || stick.Y > dead) b |= Buttons.Up;
        if (p.DPad.Down == ButtonState.Pressed || stick.Y < -dead) b |= Buttons.Down;
        if (p.DPad.Left == ButtonState.Pressed || stick.X < -dead) b |= Buttons.Left;
        if (p.DPad.Right == ButtonState.Pressed || stick.X > dead) b |= Buttons.Right;
        return SanitizeDpad(b);
    }

    // Opposing directions at once confuse many games; real pads cannot press them together.
    static Buttons SanitizeDpad(Buttons b)
    {
        if ((b & (Buttons.Up | Buttons.Down)) == (Buttons.Up | Buttons.Down))
            b &= ~(Buttons.Up | Buttons.Down);
        if ((b & (Buttons.Left | Buttons.Right)) == (Buttons.Left | Buttons.Right))
            b &= ~(Buttons.Left | Buttons.Right);
        return b;
    }

    void UpdateTitle()
    {
        string title = $"NES-Ref - {_status}";
        if (_nes != null)
            title += _paused ? " - PAUSED" : $" - {_fps:0} fps";
        Window.Title = title;
    }

    // ---------------------------------------------------------------- draw

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(Color.Black);

        var viewport = GraphicsDevice.Viewport;

        // Largest 8:7 pixel-aspect image that fits the window (NES pixels are slightly wide).
        int crop = _showOverscan ? 0 : OverscanLines;
        var source = new Rectangle(0, crop, Ppu.Width, Ppu.Height - 2 * crop);
        float aspect = source.Width * 8f / 7f / source.Height;
        float w = viewport.Width, h = viewport.Width / aspect;
        if (h > viewport.Height)
        {
            h = viewport.Height;
            w = h * aspect;
        }
        var dest = new Rectangle((int)((viewport.Width - w) / 2), (int)((viewport.Height - h) / 2), (int)w, (int)h);

        _spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        if (_nes != null)
        {
            _screen.SetData(_nes.Ppu.FrameBuffer);
            _spriteBatch.Draw(_screen, dest, source, Color.White);
        }
        else
        {
            DrawIdleScreen(dest);
        }
        _spriteBatch.End();

        base.Draw(gameTime);
    }

    // Without a font, show a simple "insert cartridge" outline.
    void DrawIdleScreen(Rectangle dest)
    {
        _spriteBatch.Draw(_pixel, dest, new Color(24, 24, 32));
        int cw = dest.Width / 3, ch = dest.Height / 3;
        var cart = new Rectangle(dest.Center.X - cw / 2, dest.Center.Y - ch / 2, cw, ch);
        _spriteBatch.Draw(_pixel, cart, new Color(90, 90, 100));
        var label = new Rectangle(cart.X + cw / 8, cart.Y + ch / 6, cw * 3 / 4, ch / 2);
        _spriteBatch.Draw(_pixel, label, new Color(180, 40, 40));
        int pins = 10;
        for (int i = 0; i < pins; i++)
        {
            int px = cart.X + cw / 8 + i * (cw * 3 / 4) / pins;
            _spriteBatch.Draw(_pixel, new Rectangle(px, cart.Bottom - ch / 8, Math.Max(2, cw / 40), ch / 10), new Color(200, 170, 60));
        }
    }
}
