namespace vietlabs.fr2
{
    internal partial class FR2_RefDrawer
    {
        public enum GroupMode
        {
            Dependency,
            Depth,
            Type,
            Extension,
            Folder,
            Atlas,
            AssetBundle,
            Bundle,
            None,
            Hierarchy,
            Component,
            GameObject,
            Property,
        }

        internal static readonly GroupMode[] AssetGroupModes = {
            GroupMode.Dependency, GroupMode.Depth, GroupMode.Type,
            GroupMode.Extension, GroupMode.Folder, GroupMode.Atlas, GroupMode.AssetBundle
        };
        
        internal static readonly GroupMode[] SceneGroupModes = {
            GroupMode.Hierarchy, GroupMode.Component,
            GroupMode.GameObject, GroupMode.Property
        };
        
        internal static readonly GroupMode[] SceneAssetUsedByModes = {
            GroupMode.Hierarchy, GroupMode.None
        };
        
        internal static readonly GroupMode[] SceneGOUsesModes = {
            GroupMode.Component, GroupMode.Hierarchy, GroupMode.None
        };
        
        internal static readonly GroupMode[] SceneGOUsedByModes = {
            GroupMode.GameObject, GroupMode.Hierarchy, GroupMode.None
        };
        
        internal static readonly GroupMode[] ToolGroupModes = {
            GroupMode.Type, GroupMode.Extension, GroupMode.Folder
        };

        internal static readonly GroupMode[] AddressableGroupModes = {
            GroupMode.Bundle, GroupMode.Folder, GroupMode.Type,
            GroupMode.Extension, GroupMode.None
        };
    }
}
