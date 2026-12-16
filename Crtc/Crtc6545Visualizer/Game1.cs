using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using Mos6545;

namespace Crtc6545Visualizer;

/// <summary>
/// Drives a <see cref="Crtc6545"/> in a simple 40x25 text mode (8x8 character cells) and
/// renders the resulting CCLK-accurate video stream to the screen, reading glyphs from the
/// built-in <see cref="Font8x8"/> bitmap font and pulling characters from an emulated
/// display-RAM byte array addressed by the chip's MA output.
/// </summary>
public class Game1 : Game
{
    private const int Columns = 40;
    private const int Rows = 25;
    private const int ScanLinesPerRow = 8; // R9 = 7 (0-based "maximum scan line address")
    private const int CellWidth = 8;
    private const int ScreenWidth = Columns * CellWidth;       // 320
    private const int ScreenHeight = Rows * ScanLinesPerRow;   // 200
    private const int PixelScale = 3;

    private readonly GraphicsDeviceManager _graphics;
    private SpriteBatch _spriteBatch = null!;
    private Texture2D _frameTexture = null!;

    private readonly Crtc6545 _crtc = new();
    private readonly byte[] _displayRam = new byte[Columns * Rows];
    private readonly Color[] _framebuffer = new Color[ScreenWidth * ScreenHeight];

    private static readonly Color PhosphorOn = new(64, 255, 96);
    private static readonly Color PhosphorOff = new(4, 20, 8);

    public Game1()
    {
        _graphics = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = ScreenWidth * PixelScale,
            PreferredBackBufferHeight = ScreenHeight * PixelScale,
        };
        Content.RootDirectory = "Content";
        IsMouseVisible = true;
        Window.Title = "MOS 6545 CRTC Visualizer";
    }

    protected override void Initialize()
    {
        ConfigureCrtc();
        FillDisplayRam();
        base.Initialize();
    }

    private void ConfigureCrtc()
    {
        const int totalChars = Columns + 10;   // includes horizontal blanking
        const int totalRows = Rows + 3;        // includes vertical blanking

        SetRegister(Crtc6545.HorizontalTotal, totalChars - 1);
        SetRegister(Crtc6545.HorizontalDisplayed, Columns);
        SetRegister(Crtc6545.HorizontalSyncPosition, Columns + 2);
        SetRegister(Crtc6545.SyncWidths, 0x44);           // 4-char HSYNC, 4-line VSYNC
        SetRegister(Crtc6545.VerticalTotal, totalRows - 1);
        SetRegister(Crtc6545.VerticalTotalAdjust, 0);
        SetRegister(Crtc6545.VerticalDisplayed, Rows);
        SetRegister(Crtc6545.VerticalSyncPosition, Rows + 1);
        SetRegister(Crtc6545.ModeControl, 0);
        SetRegister(Crtc6545.ScanLines, ScanLinesPerRow - 1);
        SetRegister(Crtc6545.CursorStart, 0x60);          // blink, 1/32 field rate
        SetRegister(Crtc6545.CursorEnd, ScanLinesPerRow - 1);
        SetRegister(Crtc6545.StartAddressHigh, 0);
        SetRegister(Crtc6545.StartAddressLow, 0);
        SetRegister(Crtc6545.CursorHigh, 0);
        SetRegister(Crtc6545.CursorLow, 0);
    }

    private void SetRegister(int reg, int value)
    {
        _crtc.Write(false, (byte)reg);
        _crtc.Write(true, (byte)value);
    }

    private void FillDisplayRam()
    {
        const string message = "HELLO FROM THE MOS 6545 CRTC VISUALIZER! ";
        for (int i = 0; i < _displayRam.Length; i++)
            _displayRam[i] = (byte)message[i % message.Length];
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _frameTexture = new Texture2D(GraphicsDevice, ScreenWidth, ScreenHeight);
    }

    protected override void Update(GameTime gameTime)
    {
        if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed || Keyboard.GetState().IsKeyDown(Keys.Escape))
            Exit();

        RenderOneFrame();

        base.Update(gameTime);
    }

    /// <summary>Clocks the CRTC through exactly one complete frame, painting the framebuffer as it goes.</summary>
    private void RenderOneFrame()
    {
        long startFrame = _crtc.Frame;
        do
        {
            _crtc.Clock();

            if (_crtc.DisplayEnable)
            {
                int pixelRow = _crtc.Row * ScanLinesPerRow + _crtc.RA;
                int pixelColBase = _crtc.Column * CellWidth;
                if (pixelRow >= 0 && pixelRow < ScreenHeight && pixelColBase >= 0 && pixelColBase + CellWidth <= ScreenWidth)
                {
                    byte ch = _displayRam[_crtc.MA % _displayRam.Length];
                    byte[] glyph = Font8x8.GetGlyph(ch);
                    byte rowBits = glyph[_crtc.RA % glyph.Length];
                    bool cursorHere = _crtc.Cursor;

                    for (int bit = 0; bit < CellWidth; bit++)
                    {
                        bool on = ((rowBits >> bit) & 1) != 0;
                        if (cursorHere) on = !on;
                        _framebuffer[pixelRow * ScreenWidth + pixelColBase + bit] = on ? PhosphorOn : PhosphorOff;
                    }
                }
            }
        }
        while (_crtc.Frame == startFrame);

        _frameTexture.SetData(_framebuffer);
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
