namespace GameData.Resources.World;

/// <remarks><b>Deliberately unread</b>: these four words are the travel view's rect, read into
/// pRenderView->viewport (Load_zone_dat @0x73070), where the 3D view is cleared and set up and the party
/// arrow centred (drawMap @0x21711 and worldRender_frameFull @0x21941). The port's IWorldViewport takes START.DAT's rect instead,
/// which the original reads into pRenderViewDescriptor_3DC00, the combat arena's view (LoadSTART.DAT @0x41620; its tile
/// projection and cursor pick, the original's project_tileToScreen @0x2d46c and project_cursorToWorldTile @0x2d4b2). Both
/// ship (13,11,294,101), so nothing differs until a mod changes one of them (TASK-350).</remarks>
public class ZoneBounds : IResource {
    public ZoneBounds(string id) { Id = id; }
    public ushort XOffset { get; set; }
    public ushort YOffset { get; set; }
    public ushort Width { get; set; }
    public ushort Height { get; set; }
    public ResourceType Type => ResourceType.DAT;
    public string Id { get; }
}
