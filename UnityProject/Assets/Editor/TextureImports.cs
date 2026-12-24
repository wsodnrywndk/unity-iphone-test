using UnityEditor;
internal sealed class HockeyTextureImports : AssetPostprocessor {
    private void OnPreprocessTexture(){
        if(!assetPath.Contains("/Resources/KHL/"))return;
        if(assetPath.EndsWith("_normal.png"))((TextureImporter)assetImporter).textureType=TextureImporterType.NormalMap;
        if(assetPath.EndsWith("_rough.png"))((TextureImporter)assetImporter).sRGBTexture=false;
    }
}
