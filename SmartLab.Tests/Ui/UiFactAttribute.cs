namespace SmartLab.Tests.Ui;

/// <summary>A system test through the web app; skipped when SMARTLAB_WEB_DIR does not point to the web project.</summary>
public sealed class UiFactAttribute : FactAttribute
{
    public UiFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(WebApp.WebDir))
            Skip = $"System test through the web app: set {WebApp.WebDirVariable} to the folder of the SmartLabKit web project";
    }
}
