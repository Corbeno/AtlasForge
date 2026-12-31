namespace AtlasForge;

/// <summary>Editor dimensions and pointer distances use logical pixels.</summary>
public static class UiMetrics
{
    /// <summary>Initial width.</summary>
    public const int InitialWidth = 1440;

    /// <summary>Initial height.</summary>
    public const int InitialHeight = 900;

    /// <summary>Min window width.</summary>
    public const int MinWindowWidth = 1040;

    /// <summary>Min window height.</summary>
    public const int MinWindowHeight = 640;

    /// <summary>Default width of the right dock.</summary>
    public const int InspectorWidth = 410;

    /// <summary>Pause after typing before valid tag edits apply.</summary>
    public const int TagEditDelayMs = 500;

    /// <summary>Inspector input font.</summary>
    public const double InspectorInputFont = 15;

    /// <summary>Control height.</summary>
    public const int ControlHeight = 34;

    /// <summary>Icon drawing size before scaling.</summary>
    public const int IconCanvas = 24;

    /// <summary>Icon size.</summary>
    public const int IconSize = 18;

    /// <summary>Time between EditorEvent.Tick calls.</summary>
    public const int StatusIntervalMs = 500;

    /// <summary>Delay after moving the camera before saving the view.</summary>
    public const int ViewSaveDelayMs = 800;

    /// <summary>Features per batch when merging downloads.</summary>
    public const int MergeBatchSize = 768;

    /// <summary>Pick radius.</summary>
    public const int PickRadius = 8;

    /// <summary>Snap radius.</summary>
    public const int SnapRadius = 9;

    /// <summary>Insert radius.</summary>
    public const int InsertRadius = 12;

    /// <summary>Pointer movement needed to count as a drag.</summary>
    public const int DragThreshold = 3;

    /// <summary>Icon stroke.</summary>
    public const double IconStroke = 1.85;

    /// <summary>Body font.</summary>
    public const double BodyFont = 13;

    /// <summary>Small font.</summary>
    public const double SmallFont = 12;

    /// <summary>Caption font.</summary>
    public const double CaptionFont = 11;

    /// <summary>Title font.</summary>
    public const double TitleFont = 18;

    /// <summary>Section font.</summary>
    public const double SectionFont = 15;

    /// <summary>Card radius.</summary>
    public const double CardRadius = 10;

    /// <summary>Card padding.</summary>
    public const double CardPadding = 6;
}
