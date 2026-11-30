using UnityEngine;

namespace DeadAlive.World
{
    /// <summary>
    /// Adds per-tile content (water, roads, buildings…) when a terrain tile is built and removes it when the tile
    /// unloads. Providers register with <see cref="WorldStreamer.RegisterProvider"/>.
    /// </summary>
    public interface ITileContentProvider
    {
        void OnTileBuilt(Vector2Int tile);
        void OnTileUnloaded(Vector2Int tile);
    }
}
