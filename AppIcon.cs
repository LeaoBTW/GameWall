namespace GameWall;

/// <summary>Ícone do muro de tijolos, embutido no programa.</summary>
public static class AppIcon
{
    public static Icon Get(Size size)
    {
        using var s = typeof(AppIcon).Assembly.GetManifestResourceStream("muro.ico");
        return s == null ? SystemIcons.Application : new Icon(s, size);
    }

    public static Icon Small => Get(SystemInformation.SmallIconSize);
    public static Icon Large => Get(SystemInformation.IconSize);
}
