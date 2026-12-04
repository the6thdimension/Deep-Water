namespace vietlabs.fr2
{
    internal partial class FR2_Asset
    {
        internal bool IsInScope()
        {
            return FR2_SettingExt.IsPathInScope(assetPath);
        }
    }
}
