using Battleship.Platform;

namespace Battleship.App;

static class Entry
{
    static int Main() => GameMain.Run(() => new SdlWindow("Battleship", 1170, 540));
}
