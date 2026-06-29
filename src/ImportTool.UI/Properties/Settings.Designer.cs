namespace ImportTool.UI.Properties
{
    internal sealed class Settings
    {
        public static Settings Default { get; private set; }

        static Settings()
        {
            Default = new Settings();
        }
    }
}
