using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using R2C02_02;

namespace R2C02Viewer;

// The television: it runs the PPU and shows the colors that come out.
public class Viewer : Game
{
    private const int Scale = 3;

    private const double FramesPerSecond = 60.0988;

    private readonly Ppu _ppu = new(TestTile.Chr(), TestTile.Nametable());
    private readonly Color[] _pixels = new Color[Ppu.Width * Ppu.Height];

    private SpriteBatch _spriteBatch = null!;
    private Texture2D _screen = null!;

    public Viewer()
    {
        _ = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = Ppu.Width * Scale,
            PreferredBackBufferHeight = Ppu.Height * Scale,
        };
        TargetElapsedTime = TimeSpan.FromSeconds(1 / FramesPerSecond);
        IsMouseVisible = true;
        Window.Title = "R2C02";
    }

    protected override void LoadContent()
    {
        _spriteBatch = new SpriteBatch(GraphicsDevice);
        _screen = new Texture2D(GraphicsDevice, Ppu.Width, Ppu.Height);
    }

    // Called once per NES frame
    protected override void Update(GameTime gameTime)
    {
        if (Keyboard.GetState().IsKeyDown(Keys.Escape)) Exit();

        RunFrame();
        base.Update(gameTime);
    }

    private void RunFrame()
    {
        for (int i = 0; i < Ppu.DotsPerScanline * Ppu.ScanlinesPerFrame; i++)
        {
            _ppu.Tick();

            // Pixel 0 of a line comes out on dot 1
            if (_ppu.IsVisible)
                _pixels[_ppu.Scanline * Ppu.Width + _ppu.Dot - 1] = Palette.Colors[_ppu.Color];
        }
    }

    protected override void Draw(GameTime gameTime)
    {
        _screen.SetData(_pixels);

        _spriteBatch.Begin(samplerState: SamplerState.PointClamp);
        _spriteBatch.Draw(_screen, GraphicsDevice.Viewport.Bounds, Color.White);
        _spriteBatch.End();

        base.Draw(gameTime);
    }
}
