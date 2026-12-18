namespace ArtificialLife.Observation;

/// <summary>Public rendering data. Internal components and control capabilities stay in the local observation protocol.</summary>
public sealed record PublicScene(int SchemaVersion, DateTimeOffset ObservedAt, string Status,
    string? SessionId, string Epoch, long Sequence, long Age, long Revision, double Width, double Height,
    PublicEntity[] Entities, PublicMapLayer[]? MapLayers = null, PublicEvolution? Evolution = null);

public sealed record PublicEntity(string Id, double X, double Y, PublicAppearance[] Appearance,
    long? Branch = null, string? Species = null, PublicBodyPart[]? Parts = null);
public sealed record PublicBodyPart(string Key, string Shape, string Color, double Size, string? Attachment);
public sealed record PublicEvolution(string Version, long Events, int Columns, int Rows, System.Text.Json.JsonElement Populations);

public sealed record PublicAppearance(string Key, string? Sprite, string Color, int Layer, string? Label, string Primitive, double? Size,
    double Rotation, double Scale, double Alpha, bool Visible);

/// <summary>Optional overlays carried by scene v2, independent of physical systems.</summary>
public sealed record PublicMapLayer(string Id, string Label, string Description, string Unit,
    string Color, double Minimum, double Maximum, PublicMapGrid? Grid = null, PublicMapMarker[]? Markers = null);
public sealed record PublicMapGrid(int Columns, int Rows, double[] Values, bool Smooth = false);
public sealed record PublicMapMarker(string EntityId, double Value, string Color, double Opacity);
