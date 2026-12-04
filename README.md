# VFX Hub — Unity 特效资源中心

个人特效资产管理系统：**独立资源库 + Windows 桌面管理器 + Unity 编辑器插件**。按需导入、依赖完整、冲突先检、删除有保护。不点导入，插件不碰当前项目。

## 目录结构

```
VFXHub/              Unity 插件（UPM 包结构）
VFXHub.Desktop/      独立 Windows 资源库管理器（WPF + C#）
VFXLibrary/          特效资源库（数据，不入库到 git）
  index.json         库索引（分类、贴图分类、条目列表）
  desktop-order.json 桌面管理器保存的手动顺序
  entries/<id>/      一个特效一个条目：manifest.json + files/Assets/... + thumb.png
  incoming/          旧版脚本的待入库包放在 staged/，条目写入成功后自动清理临时副本
  shader-state.json  各项目的 Shader 套件安装台账
shader/              第三方 Shader 安装包放置处（空目录，包体因许可证不入库，见 shader/README.md）
入库投递.bat         不打开 Unity 也能往库里投递资源（拖文件夹或 .unitypackage 上去）
logs/                本地批处理自检日志（不入库）
```

## Windows 桌面管理器

打开放在仓库 `dist/VFXHub.LibraryManager/` 下的 `VFXHub.LibraryManager.exe`。从源码构建需要 .NET 8 SDK。在仓库根目录运行下面的命令。

```powershell
dotnet publish .\VFXHub.Desktop -c Release -r win-x64 --self-contained false -o .\dist\VFXHub.LibraryManager
```

框架依赖版需要 Windows x64 .NET 8 Desktop Runtime。桌面管理器默认查找旁边或上层的 `VFXLibrary`，也可以点「选择资源库」与插件使用同一文件夹。

1. 拖入 `.unitypackage`、贴图或贴图文件夹，勾选想保留的资源组并入库。
2. 在「特效与资源组」或「贴图墙」中搜索、分类、改显示名。切换到「手动顺序」后，可拖拽或用「上移」「下移」调整。全库和各分类各自保存顺序。
3. 回到 Unity 的 VFX Hub，点「刷新」，选择单个特效或贴图导入。静态封面可以使用包内预览或自行指定图片。

## 安装 Unity 插件

**只用一种方法：Unity 自带的 Package Manager 界面装。不用改任何 JSON，也不用管路径怎么写。**

1. 打开你的 Unity 工程
2. 菜单 **Window → Package Manager**
3. 左上角 **`+` → Add package from disk...**
4. 在文件对话框里选中插件文件夹里的 `VFXHub/package.json`
5. 点「打开」，Unity 自动登记依赖、自动编译

完成后菜单出现 **Window → VFX Hub**，点开即用。

包名、路径的斜杠方向、`packages-lock.json` 全部由 Unity 处理，所以没有写错的可能。第一次编译要等十几秒。

### 拿到 zip 的人怎么装

1. 下载 `VFX-HUB-v0.1.zip`，解压到任意位置（比如 `E:\Tools\VFX-HUB-v0.1`）
2. 按上面 5 步装，第 4 步选到 `E:\Tools\VFX-HUB-v0.1\VFXHub\package.json`
3. 回 Unity 等编译完 → 菜单 **Window → VFX Hub**，点开就能用

注意：zip 里的 `VFXLibrary`（特效库）和 `shader`（第三方 shader 包）是**空槽位**，只有说明文件。特效资源要另外把 `VFXLibrary` 文件夹拷给他，shader 包要他自己有授权才行。

### 加完之后，剩下的全自动

1. Unity 自己把这条依赖写进 `Packages/packages-lock.json`（`"source": "local"`），不需要手动维护
2. 脚本编译完成后菜单出现 **Window → VFX Hub**
3. 第一次打开窗口，插件自动创建资源库骨架：`VFXLibrary/entries/` 和 `VFXLibrary/index.json`；shader 槽位默认也在插件旁边（`VFXHub/../shader`），窗口里都能改路径并一键重置默认

卸载：**Window → Package Manager** → 左侧切到 **In Project** → 选中 **VFX Hub** → 右下角 **Remove**。工程里不会留下任何文件。

### 附：手改 manifest（只有要一次配多个工程时才需要）

正常情况用不着这节，上面的界面法更省事。

在工程的 `Packages/manifest.json` 的 `"dependencies": { ... }` 里加一行：

```json
"com.wangshihan.vfxhub": "file:D:/effect plugin/VFXHub"
```

| 哪一半 | 内容 | 要不要动 |
|---|---|---|
| 冒号左边 | `"com.wangshihan.vfxhub"` | **永远不要改**。这是插件的包名，写死在 `VFXHub/package.json` 的 `"name"` 字段里，和用户名、设备、路径都无关，所有人一样 |
| 冒号右边 | `"file:..."` | **只改这里**，换成你自己电脑上 `VFXHub` 文件夹的实际位置 |

右边路径怎么拿：资源管理器双击进 `VFXHub` 文件夹 → 点一下上方地址栏（整条路径变蓝）→ `Ctrl+C` → 粘到 `file:` 后面 → 把里面所有 `\` 换成 `/`。

例：`D:\effect plugin\VFXHub` → `"file:D:/effect plugin/VFXHub"`；`E:\Tools\VFX-HUB\VFXHub` → `"file:E:/Tools/VFX-HUB/VFXHub"`。

必须正斜杠的原因：`manifest.json` 是 JSON，`\` 是转义符起始，`\e` 这类是非法转义，Unity 解析出来就是错路径。结尾要包含 `VFXHub` 这一层。

### 为什么这么设计

**为什么用 `file:` 引用，而不是把脚本拷进每个工程的 `Assets/`**

- **单一真源**：代码只有一份。改了插件，所有引用它的工程下次打开就生效；拷进 Assets 的方式每个工程一份副本，改一次要同步 N 份，必然出现版本漂移
- **不污染工程**：`Packages/manifest.json` 里一行依赖是 Unity 官方的包引用方式，工程 `Assets/` 里零文件，删掉那行就干净卸载
- **库和 shader 才有稳定的"家"**：资源库和 shader 槽位放在插件目录旁边（`VFXHub/../VFXLibrary`、`VFXHub/../shader`）。如果插件被拷进某个工程的 `Assets/`，那条推导路径就变成 `Assets/VFXLibrary`，Unity 会把你 1.2G 的特效当工程资源重新导入——慢且危险。所以本插件只走 `file:` 引用，不走 `.unitypackage` 导入到 Assets

**为什么每个工程都要加一行（不是装一次全局可用）**

这是 Unity 自身的机制：包依赖是**工程级**的，`manifest.json` 每个工程各一份，Unity 没有"机器级插件"这一层（要走那条路需要私有 registry 或 Git 依赖发布）。

但要注意区分两层东西：

- **插件是工程级的** → 每个工程加一行
- **资源库是机器级共享的** → 所有工程的插件默认都指向同一个 `VFXLibrary`，所以在 A 工程存的特效，切到 B 工程打开窗口就能看到并导入；`shader/` 槽位同理，四个套件在任何工程都列得出来

**为什么"装了没装 shader"要按工程分别记账**

Shader 套件是**装进当前项目**的（NB 进 `Packages/`，熊猫/阿瑞/ASE 进 `Assets/`），属于项目内容，不是全局内容。所以 `VFXLibrary/shader-state.json` 按项目根路径分组记录安装台账：A 工程装了 NB 不会让 B 工程以为自己也装了，卸载也只清自己那份。

**为什么兼容性只标记不转换**

自动改管线/降级版本会静默修改资源内容，出问题很难追回。所以插件只记录"保存时用的 Unity 版本 + 管线"，导入时对比当前工程给出 兼容/警告/不兼容/未验证 四态标记，改不改由你决定。

### 两个已知坑

- 「资源库路径」和「导入到」按工程保存在 EditorPrefs 中，关闭窗口后会保留。点输入框旁边的「默认」按钮可重置并保存。升级后，未单独设置资源库路径的工程会继续使用旧版全局路径（如有）。
- 插件的 UPM 最低版本为 **Unity 2022.3**，实测环境为 **Unity 2022.3 URP**。内置管线工程仍可打开插件，兼容性标记不拦截导入。


## 使用流程

**入库（项目 → 库）**
- 在 Project 里选中预制体 → 「保存选中到资源库」；重复保存同一个根预制体会问你要不要更新原条目
- 选中整个特效文件夹 → 「批量入库」：自动按根预制体拆成一个个条目，嵌套子预制体随主特效走，已在库的跳过

**导入（库 → 项目）**
- 条目详情可勾选单个文件 → 「导入所选」只取需要的部件；「导入全部」取整条
- 同 GUID 且内容相同 → 复用项目已有资源（报告里显示"项目已有"和它的位置）；内容不同 → 跳过不覆盖并告警
- 目标路径默认 `Assets/VFXHubImported`，可改可重置

**外部资源进库（不用先开 Unity）**
- 把文件夹或 `.unitypackage` 拖到 `入库投递.bat` 上
- 打开 Unity → 窗口顶部出现提示条 → 文件夹投递点「收编外部文件夹」，包投递点「解包unitypackage入库」（一个包含多个特效时按预制体自动拆条目）

**Shader 库**
- 第三个标签页：识别 `shader/` 里的套件，一键安装到当前项目、卸载前扫描项目内引用、手动装的可「收编」纳入卸载管理
- 兼容性只做标记（兼容/警告/不兼容/未验证），不自动改管线或版本

**浏览**
- 特效库 / 纹理墙 两个标签，分类各自独立；卡片支持 Ctrl 点选、Shift 连选、批量删除、双击定位到 Project
- 条目的根 Prefab 已在当前项目中时，可从卡片拖到 Scene 实例化。项目里找不到它时，插件会提示先导入。
- 预览图由插件在场景里实跑粒子系统渲染生成；贴图预览支持 png/jpg/tga

## Shader 套件兼容性（实测/标记）

下表记录的是各 Shader 套件自身的兼容性。

| 套件 | 2022.3 URP | 2020.3 URP | Built-in |
|---|---|---|---|
| NB 特效材质 2.0.5（UPM 包 com.xuanxuan.nb.fx） | 实测通过 | 未验证 | 不兼容 |
| 熊猫超级材质 URP V1.1（散文件，折射需加 PandaGrab RendererFeature） | 实测通过 | 不兼容（UniversalForwardOnly Pass 不渲染） | 不兼容 |
| 阿瑞 Shader 1.0（.unitypackage） | 用户实测可用 | 用户确认可跑 | 不兼容 |
| Amplify Shader Editor 1.9.8（.unitypackage） | 两版本可跑 | 两版本可跑 | — |

## 设计原则

- 资源库独立于项目；库里的文件是**原样字节拷贝 + 保留 .meta GUID**，不做任何管线/版本转换，兼容性只标记不修改
- 每个特效条目自带完整依赖闭包（共享贴图/材质在各条目各存一份），因此单个条目文件夹拷给别人也能独立使用；代价是库体积有重复，导入项目时按 GUID 去重
- 所有破坏性操作（删除条目、批量删除、卸载 shader、覆盖冲突）先确认再动手

## 自检

插件内置批处理自检入口，可在不开 GUI 的情况下验证：

```
Unity.exe -batchmode -projectPath <工程> -quit -executeMethod VFXHub.VfxSelfTest.Run
VFXHub.VfxPackagerSelfTest.Run / VfxImporterSelfTest.Run / ShaderSuiteSelfTest.Run / VfxPreviewSelfTest.Run
```

自检使用 `%TEMP%` 下的临时库和 `Assets/VFXHubSelfTestTmp` 临时资源，跑完自动清理。

## 开发阶段

1. ✅ 库格式 + 入库 + 导入 + 窗口界面 + Shader 管理器 + 兼容性标记 + 外部投递
2. 🚧 独立外部管理器（共享核心类库，薄 UI）。Windows v0.1 已可用，两端共用资源库格式，并直接编译部分同一份 C# 源码。独立核心类库尚未拆出。
3. 跨管线/多版本适配管理
4. 增量同步、导入后验证、备份回滚

## 测试环境

Unity 2022.3.62f3c1 URP，测试工程 `D:\UNITY\CESHI`。
