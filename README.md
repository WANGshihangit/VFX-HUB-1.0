# VFX Hub 2.0 | Unity 特效资源管理工具

面向实时特效制作和技术美术的轻量化资源复用工具。由 Unity Editor 插件与 Windows 桌面管理器组成，两端共享本地资源索引。

## 核心功能

- 不将整份原始特效包复制进资源库：直接索引本地 .unitypackage 中的 Prefab 路径、GUID 和关联依赖。
- 静态缩略图与按需动态预览：首次录制由 Unity 临时环境完成，后续复用低分辨率预览缓存。桌面端可以浏览已录制的预览。
- 从 Unity 插件卡片拖到 Project 或 Scene，按需导入资源和依赖；Scene 中完成实例化。贴图支持拖入 Project 和兼容的 Inspector 槽位。
- 默认集中导入至 Assets/VFXHubImported，按 Prefabs、Materials、Textures 等分类；检测已有 GUID 与内容冲突，不静默覆盖。
- 现有工程中的 Prefab、贴图和 Shader 可以导出为新的原始资源包并登记至索引。
- Shader 套件管理功能保留；渲染管线和版本差异只作提示，不自动转换 Shader。

## 安装 Unity 插件（推荐：Git URL）

环境：Unity 2022.3；主要开发及验收环境为 2022.3.62f3c1 / URP 14.0.12。电脑需安装 Git 并将 Git 加入 PATH。

1. 打开 Unity → Window → Package Manager。
2. 点击左上角 + → Add package from git URL。
3. 粘贴以下地址，点击 Add：

```text
https://github.com/WANGshihangit/VFX-HUB-1.0.git?path=/VFXHub#main
```

4. 编译后打开 Window → VFX Hub → 打开窗口。通过资源库路径选择一个独立、可写的本地目录（不要把资源库放入 Unity 的 PackageCache）。导入目标默认为 Assets/VFXHubImported，可在界面中修改。
5. 将自己有权使用的原始资源包登记入库，然后浏览、预览和拖拽所需资源。公开仓库不附带示例特效或第三方 Shader 资产。

Git URL 的 path 参数指向包含 package.json 的 VFXHub 子目录，参考 [Unity 2022.3 官方文档](https://docs.unity3d.com/cn/2022.3/Manual/upm-git.html)。后续更新时可在 Package Manager 重新添加同一 URL。本版尚未在全新工程中进行 Git URL 安装实测。

**离线安装：** 下载或克隆本仓库，在 Package Manager 选择 Add package from disk，打开 VFXHub/package.json。插件与资源库分别保存，避免把源资产放到 Unity 的 Assets 内。

## Windows 桌面管理器

### 免编译 Windows 下载（推荐）

[下载 VFX Hub 2.0 Windows x64 ZIP](https://github.com/WANGshihangit/VFX-HUB-1.0/releases/tag/v2.0.0-preview.1)。解压整个压缩包，安装 .NET 8 Desktop Runtime (x64)，双击 Start-VFXHub.cmd。ZIP 同时含 VFXHub/package.json，可通过 Unity Package Manager 从磁盘安装插件。两端选择同一 VFXLibrary；所有第三方素材须自行准备。

### 从源码构建

桌面版本使用 .NET 8 / WPF，与 Unity 端共享索引数据。下载或克隆完整源码后，在仓库根目录运行：

```powershell
dotnet publish .\VFXHub.Desktop -c Release -r win-x64 --self-contained false -o .\dist\FXHub-2.0
```

需要 .NET 8 SDK；运行发布产物需要 Windows x64 .NET 8 Desktop Runtime。打开 dist/FXHub-2.0/VFXHub.LibraryManager.exe 后，选择与 Unity 端一致的本地资源库路径。生成新动态预览需要可运行的 Unity Editor；不同安装位置的机器应在启动桌面端前设置 FXHUB_UNITY 为本机 Unity.exe 的完整路径。

```powershell
$env:FXHUB_UNITY = 'C:\Program Files\Unity\Hub\Editor\2022.3.62f3c1\Editor\Unity.exe'
.\dist\FXHub-2.0\VFXHub.LibraryManager.exe
```

Windows 桌面端目前负责资源登记、浏览和预览；拖拽到 Unity Project、Scene 或 Inspector 的导入操作由 Unity 插件执行。桌面到 Unity 的跨应用拖拽不作支持承诺。

## 资源管理原则

原始素材留在用户自行选择的位置；正式库只保留索引、元数据及缩略图/动态预览缓存。真正需要的素材才从原始包读取并导入目标 Unity 工程。预览生成可能短暂创建隔离工程，结束后清理，不将整份资产永久解包为第三份副本。

建议目录：

```text
VFXHub/          Unity UPM 插件源码
VFXHub.Desktop/  Windows 管理器源码
VFXLibrary/      使用时生成的本地索引与预览（公开版为空目录占位）
shader/          自行准备的 Shader 套件目录（公开版为空目录占位）
```

## 测试与限制

- 已在 Unity 2022.3 URP 的开发环境验证部分依赖导入、重复导入、场景实例化、贴图拖拽及动态预览；Windows 桌面端 Release 构建通过。
- 不保证所有第三方资源包均可预览或兼容不同渲染管线。缺失依赖、专用 Shader、版本差异会影响结果。
- 当前源码保留原 UPM 包标识及版本字段，项目处于 2.0 开发版阶段。

## 许可证

本仓库工具源码遵循 MIT 许可证。第三方特效、贴图、模型、Shader 及其预览不包含在本次公开发布中；使用者需自行取得对应资产和许可。
