using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Mos6545;
using Nmos6502;

namespace PetEmulator;

/// <summary>
/// A Commodore PET 2001/3000 (BASIC 2 / Kernal 2, non-CRTC) machine: an
/// <see cref="Nmos6502.Cpu"/> running the real ROM set in <see cref="RealRoms"/> over a
/// <see cref="PetBus"/> memory map. The internal <see cref="Crtc6545"/> is pre-configured
/// for a fixed 40x25 text screen (standing in for the fixed-frequency video hardware the
/// real machine used instead of a programmable CRTC) and clocked once per CPU bus cycle;
/// its DE/MA/RA/Column/Row outputs are used to raster the shared screen-RAM bytes through
/// the same 8x8 bitmap font used by Crtc6545Visualizer.
/// </summary>
public class Game1 : Game
{
    private const int ScanLinesPerRow = 8;
    private const int CellWidth = 8;
    private const int ScreenWidth = PetBus.ScreenColumns * CellWidth;     // 320
    private const int ScreenHeight = PetBus.ScreenRows * ScanLinesPerRow; // 200
    private const int PixelScale = 3;

    private readonly GraphicsDeviceManager _graphics;
    private SpriteBatch _spriteBatch = null!;
    private Texture2D _frameTexture = null!;

    private readonly Crtc6545 _crtc = new();
    private readonly PetBus _bus;
    private readonly Cpu _cpu;
    private readonly KeyboardAdapter _keyboardAdapter = new();
    private readonly Color[] _framebuffer = new Color[ScreenWidth * ScreenHeight];

    private static readonly Color PhosphorOn = new(64, 255, 96);
    private static readonly Color PhosphorOff = new(4, 20, 8);

    public Game1()
    {
        _bus = new PetBus(_crtc);
        _bus.CrtcClocked += OnCrtcClocked;
        _cpu = new Cpu(_bus);
        _bus.AttachCpu(_cpu);

        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = ScreenWidth * PixelScale,
            PreferredBackBufferHeight = ScreenHeight * PixelScale,
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.Title = "Commodore PET 2001 (BASIC 2)";
    }

    protected override void Initialize()
    {
        _cpu.Reset();
        base.Initialize();
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _frameTexture = new Texture2D(GraphicsDevice, ScreenWidth, ScreenHeight);
    }

    protected override void Update(GameTime gameTime)
    {
        var keyboardState = Keyboard.GetState();
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || keyboardState.IsKeyDown(Keys.Pause))
            Exit();

        // Escape is mapped to the PET's RUN/STOP key, so route host key state into the
        // emulated keyboard matrix instead of using Escape to quit.
        _keyboardAdapter.Update(_bus.Keyboard, keyboardState);

        // One CPU cycle = one CRTC clock (they share the bus access), so running the CPU for
        // one frame's worth of cycles paints exactly one frame via OnCrtcClocked.
        _cpu.Run(_crtc.FrameLength);

        _frameTexture.SetData(_framebuffer);

        base.Update(gameTime);
    }

    private void OnCrtcClocked()
    {
        if (!_crtc.DisplayEnable) return;

        int pixelRow = _crtc.Row * ScanLinesPerRow + _crtc.RA;
        int pixelColBase = _crtc.Column * CellWidth;
        if (pixelRow < 0 || pixelRow >= ScreenHeight || pixelColBase < 0 || pixelColBase + CellWidth > ScreenWidth)
            return;

        byte ch = _bus.ScreenRam[_crtc.MA & 0x3FF];
        byte[] glyph = Font8x8.GetGlyphForScreenCode(ch);
        byte rowBits = glyph[_crtc.RA % glyph.Length];
        bool cursorHere = _crtc.Cursor;

        for (int bit = 0; bit < CellWidth; bit++)
        {
            bool on = ((rowBits >> bit) & 1) != 0;
            if (cursorHere) on = !on;
            _framebuffer[pixelRow * ScreenWidth + pixelColBase + bit] = on ? PhosphorOn : PhosphorOff;
        }
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(Color.Black);

        _spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        _spriteBatch.Draw(_frameTexture, new Rectangle(0, 0, ScreenWidth * PixelScale, ScreenHeight * PixelScale), Color.White);
        _spriteBatch.End();

        base.Draw(gameTime);
    }
}
