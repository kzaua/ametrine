package cn.starripple.launcher.tools;

/** 单个模组的描述信息，来自模组目录 JSON。 */
public class ModInfo {
    public final String id;
    public final String name;
    public final String author;
    public final String description;
    public final String version;
    public final String downloadUrl;
    public final long fileSize;
    public final String targetPackage;
    public final String category;

    public ModInfo(String id, String name, String author, String description,
                   String version, String downloadUrl, long fileSize,
                   String targetPackage, String category) {
        this.id = id;
        this.name = name;
        this.author = author;
        this.description = description;
        this.version = version;
        this.downloadUrl = downloadUrl;
        this.fileSize = fileSize;
        this.targetPackage = targetPackage;
        this.category = category;
    }
}
