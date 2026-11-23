# VFX Hub — Unity 特效资源中心

个人特效资产管理系统：**独立于项目的特效资源库文件夹 + Unity 编辑器插件**。按需导入、依赖完整、冲突先检、删除有保护。不点导入，插件不碰当前项目。

## 目录结构

```
VFXHub/              插件本体（UPM 包结构，纯 C# Editor 代码，约 290 KB）
VFXLibrary/          特效资源库（数据，不入库到 git）
  index.json         库索引（分类、贴图分类、条目列表）
  entries/<id>/      一个特效一个条目：manifest.json + files/Assets/... + thumb.png
  incoming/          外部投递的 .unitypackage 落这里，解包后移入 incoming/processed/
  shader-state.json  各项目的 Shader 套件安装台账
shader/              第三方 Shader 安装包放置处（空目录，包体因许可证不入库，见 shader/README.md）
入库投递.bat         不打开 Unity 也能往库里投递资源（拖文件夹或 .unitypackage 上去）
logs/                本地批处理自检日志（不入库）
```

## 安装

方式一（本地引用，开发时用这个）：在目标工程的 `Packages/manifest.json` 加一行

```json
"com.wangshihan.vfxhub": "file:D:/effect plugin/VFXHub"
```

方式二（发给别人）：把 `VFXHub/` 整个文件夹拷到对方任意位置，同样用 `file:` 引用；资源库默认落在 `VFXHub/../VFXLibrary`，插件窗口里可改路径并一键重置默认。

打开窗口：菜单 **Window → VFX Hub**。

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
- 特效库 / 纹理墙 两个标签，分类各自独立；卡片支持 Ctrl 点选、Shift 连选、批量删除、双击定位到 Project、拖到 Scene 实例化
- 预览图由插件在场景里实跑粒子系统渲染生成；贴图预览支持 png/jpg/tga

## Shader 套件兼容性（实测/标记）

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
2. 独立外部管理器（共享核心类库，薄 UI）
3. 跨管线/多版本适配管理
4. 增量同步、导入后验证、备份回滚

## 测试环境

Unity 2022.3.62f3c1，测试工程 `D:\UNITY\CESHI`（2020.3 按用户决定不做真机验证，标记为未验证）。
