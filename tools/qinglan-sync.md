# QingLan → GuilinEye A01 同步手册

源工程：`D:\Unity\场景测试`，源场景：`Assets/Scenes/QingLan_Effect.unity`
目标：`unity/GuilinEye/Assets/_Project/Modules/A01/Scenes/A01.unity`（第一个场景本尊）

用户说“同步”时，代理（或人工）执行：

1. **先让源场景存盘**：源工程编辑器里 QingLan_Effect 场景不得有未保存改动（以磁盘文件为准同步）。
2. **刷新依赖清单**：在源工程编辑器执行 eval，把 GetDependencies 写回 `tools/qinglan-deps.txt`（新增贴图/改脚本引用后必须做）。
3. **搬文件**：`python tools/sync_qinglan.py`
   - 按依赖清单复制实际用到的 QingLan/BoatmanRaft/SkyMaster 文件+`.meta`（保留 GUID）
   - Crest 复制核心整夹 `Assets/Crest/Crest`（不搬 1.8GB 的 Crest-Examples，仅 2 个被引用的设置文件）
   - SkyMaster 脚本复制 Scripts 子集（排除 Airplane/Water/WebGL demo/Editor 目录及 SKYMASTER_Demo* 演示控制器），另加 ARTnGAME 的 LightCollisionsPDM
   - 源场景存到暂存区 `_Project/Modules/A01/QingLanSource/QingLan_Effect.unity`
   - 目标端补丁重打：`QingLanRaftWaveSequencer` 去 Space/E 键盘触发；`SkyMasterManager` 去 WaterHandlerSM 引用处
4. **合并场景**：`python tools/merge_qinglan_a01.py`（可重跑，幂等：先剔除已合并的 QingLan 文档再合并）
5. **验证**：在目标工程编辑器打开 A01 → Play → 按 `1`（MockInput 模拟 S3）应看到船夫挥手（排队后当前撑篙周期结束时切挥手帧）；无新增 Console 错误。无目标版本编辑器时可用已验证的副本办法（见文末）。

## 交互映射（移植时的改动都在目标侧，源工程不动）

| 源 QingLan_Effect | GuilinEye A01 |
|---|---|
| Space/E 键、BoatmanWaveButton 的 Wave 按钮 | **Femto Bolt S3 摄像头** `S3-ENTRY` 区 presence（真实硬件经 SensorHub；编辑器按 `1` 是 MockInput 模拟同一事件） |
| `QingLanRaftWaveSequencer.triggerWaveNow` | `A01Installation.OnAction("greet")` 发布 `a01.qinglan.wave` → `QingLanSensorBridge` 设置 `triggerWaveNow` |
| 挥手帧播完回撑篙 | 沿用源行为；ModuleKit 给 greet 加 90s 冷却（A01 配置） |

A01 的占位色块层已停建（真实画面由 QingLan 场景提供），StatusMarker 在含 QingLanRaft 的场景中隐藏。

## 目标工程首次打开（Unity 6000.6）要做的事

1. 菜单 `GuilinEye > QingLan > 应用 URP 管线设置`：自动加 URP 包并把 `Assets/Settings/PC_RPAsset` 设为项目管线（包解析完重跑一次菜单）。
2. 留意：`Assets/QingLan` 等是搬入资产（约 150MB），仓库规则“不提交商业素材”——是否入 git / 用 LFS 需业主定，默认不要直接 commit 这批文件。
3. 在 `Entrance` 等组合场景里 A01 目前没有 QingLan 画面（对象只在 A01.unity 里）；组合场景集成是后续步骤（做成预制体再装配）。

## 已验证记录

- 2026-12-14 用 6000.5.5f1 打开临时副本验证（正式工程为 6000.6.10f1，未在本机安装，故正式工程验证待 6000.6 编辑器）：编译零错误；Play 按 `1` → 0.25s 内 queued、~3.5s 开始挥手；截图画面完整无粉屏。
- 验证中发现并修复的既有 bug：`ConfigModels` 4 个字典字段标 `[NonSerialized]` 导致 Newtonsoft 跳过反序列化、参数源永远加载失败（`[Boot] 参数源加载失败`）。已去掉 `[NonSerialized]`（保留 `[JsonProperty]`），与本次移植的交互链直接相关。
- 2026-12-15 A01 方向与左缘招手（目标端桥接 `QingLanSensorBridge` 运行时处理，场景 YAML 不动、同步不覆盖）：筏子由左→右改为**右→左**（朝 A02 开口方向），划到画面最左边（预测招手起始 x≈-4.7，画面左缘约 -5.9）自动排队播放招手帧，播完继续向左离场。实现要点：路径起终点互换 + 主角镜像 + 关节船夫 `faceRight=false`；招手只能在撑篙周期末帧开始，故按周期均速预测起始位置，并在每次穿越起点/回绕时用反射对齐 `_rowCycleTime` 相位，使周期末恰好落在左缘。S3 greet 触发保留不变。
- 2026-12-15 修复画面竖线：QingLan_Cliff.png.meta 的纹理 wrap 为 Repeat（0），而 Cliff 贴图最右列不透明、最左列透明，Clamp/Repeat 双线性采样在悬崖层四边形左边缘（视口 x≈0.30）混出一条竖线。已把 wrapU/wrapV/wrapW 改为 1（Clamp），并在 sync_qinglan.py 中每次同步后自动重打该补丁（patched QingLan_Cliff.png.meta wrap -> Clamp）。已用游戏视图截图扫描列像素确认竖线消失。
- 2026-12-15 山层换 4K：`Assets/QingLan/Textures/QingLan_Cliff.png` 已替换为 `A-D01-35-Mountain-4K-v2.png`（象鼻山拱岩 3840×3840 透明底），`.meta` 的 `maxTextureSize` 提到 4096、wrap 保持 Clamp，GUID 不变（材质 `QingLan_Cliff` 引用无需改）。该文件列入 `sync_qinglan.py` 的 `DEST_OWNED`：同步时若目标端存在则不从源工程覆盖；若要回退源图删除目标端该文件后重新同步即可。已截图确认场景中显示新山。
- 2026-12-15 布局对齐参考图（业主给的方形构图）：`Layer_Cliff` 放大到 `scale=(27.286,27.398,1.53)`、`position=(-0.0402,6.3074,11.6796)`，使拱岩贴图内容占画面 x[0.20..1.00]、顶 0.09～底 0.74 贴水线，拱门洞中心约 x=0.47；`Layer_Mountains` 设为 `scale=(75.355,75.355,1.0)`、`position=(-3.842,7.6551,58.9656)`，使远山主峰落在画面左侧 x≈0.067、顶 0.465、岸线约 0.73。两个变换已写入 `merge_qinglan_a01.py` 的 `LAYOUT_OVERRIDES`（每次合并自动应用），同步不会被源场景的旧变换冲掉。已 Play 截图确认构图一致。
- 2026-12-15 左侧远山/岸树“丢了”的修复：上一轮把远山层左移对齐山顶后，贴图左缘（岸树）被挤出画面。改用美术《桂林之眼_A-D01_晴岚完整分层.zip》的素材：`QingLan_Mountains.png` 换成 `A-D01-11`（连续远景，无底部倒影拖痕，1254²，meta 转 Default/Clamp/nPOTScale 0），变换设为 `pos=(1.6086,7.7579,58.9536)`、`scale=(76.4848,77.8208,1.0)`（贴图左缘=画面 x0，左峰顶 x≈0.135/顶 0.46，岸线 0.735，岸树在左下可见，门洞里可见远山）。天空/云层随后（同日）恢复源场景原样：`Layer_Sky` 关闭、`QingLanCloudDome_L1/L2` 与 `QingLanCloudParticles_A/B` 开启（skybox 两边同为 `QingLan_DawnSkybox`，本来就已同步）。三张被覆盖的贴图加入 `sync_qinglan.py` 的 `DEST_OWNED`；变换与 active 开关写入 `merge_qinglan_a01.py`（`LAYOUT_OVERRIDES` / `ACTIVE_OVERRIDES` / `apply_prefab_active_overrides`，后者处理 PrefabInstance 的 m_IsActive 修改）。已重跑合并脚本、重开场景并 Play 截图确认。
  备注：参考图左侧的“长岸线树带+更高主峰”是另一幅新画，与《晴岚》旧分层 A-D01-11 不同；如美术后续提供新版远景/岸线分层（像 4K 山那样），同样替换 `QingLan_Mountains.png` 或新增一层即可。
- 2026-12-15 水面发黑修复（与源工程对照实测）：移植文件/材质/仿真参数与源头一致（Ocean 材质与 SimSettingsWave 哈希相同、OceanRenderer 97 项字段仅运行时计数差异），但画面里筏子下方出现深色块。根因是**画质等级**：正式工程默认等级 5（Ultra，阴影距离 150 米/4 级联），源工程 PC 级为 40 米/2 级联；Crest 水面在远阴影距离下把筏子投影成一大片暗块、并在当前等级下直接渲染成青色错误色。修复：`ProjectSettings/QualitySettings.asset` 全部等级 `shadowDistance: 40`、`shadowCascades: 2`，当前等级改为 3（High 原有 40/2）。改后 Play 截图水面亮度恢复（中位亮度与源头 143 vs 148 接近），Console 0 错误。两个工程的 DynWaves 物理波纹在该机位下依然都很弱（与源头一致），可见的水波仍靠 `BoatmanWaterRipple`。
- 2026-12-15 波纹参数保持原样（用户自调）：`SphereWaterInteraction` 的 Bow/Stern 数值全部保持场景序列化原值（Bow radius 0.28 / weight 1.8，Stern radius 0.22 / weight 1.8，upDownMul 0.5），桥接与合并脚本都不再动这些字段，运行时也不会被改——波纹大小由使用者直接在 Inspector 里调 `RaftInteraction_Bow/_Stern`。排查结论保留：筏下深色条纹与 SWI trough 在 6000.6 下着色过重有关（源工程 6000.5 同参数下明显更浅）；平面反射保持开启、画质阴影距离保持 40。
  备注：编辑器 Game 窗口非方形时，`QingLanCameraRig` 的 letterbox rect 会让远处水面反射采样偏暗（源工程中方窗口无此问题）；预览请把 Game 窗口拖成正方形或选 1:1 长宽比，Player 方画幅输出不受影响。
- 2026-12-15 工程切回 Unity 6000.5.5f1 后清理（与源工程同版本）：`Packages/manifest.json` 删掉 6000.6 才有的 `com.unity.modules.tetgen`、`com.unity.modules.timelinefoundation`（6000.5.5 内置包不存在，会导致 “invalid dependencies”），URP 由 17.6.0 改回 17.5.0；删除旧 lock 并 `unity command package resolve` 重新解析。Crest 核心（12 个文件）与 Crest-Examples（32 个文件）从源工程的更新版（RenderGraph/URP 17.5 API）同步覆盖——之前用旧 API 的 Crest 在 URP 17.5 下报 `no suitable method found to override`。`sync_qinglan.py` 里 6000.6 专用的 ProfilingSample shim 补丁已移除（5.5 下直接使用源文件）。重编译通过、Console 0 错误。
- 2026-12-15 黑色水面的真正根因：**色彩空间**。正式工程 `ProjectSettings.asset` 的 `m_ActiveColorSpace` 原为 0（Gamma），而源工程 / 新测试工程为 1（Linear）——Gamma 下 Crest 水面着色/反射的波形凹陷呈深褐黑块。已把 `PlayerSettings.colorSpace` 设为 **Linear** 并保存（`m_ActiveColorSpace: 1` 已落盘）；切到 Linear 后同一场景 Game 视图水面干净（筏下亮度 ~141，与源工程一致），Console 0 错误。此前对 URP 版本/阴影距离/权重等的怀疑均非根本原因。
- 同步教训（2026-12-15）：源场景被持续编辑，依赖快照过期会导致新素材（如招手帧文件夹 `Raft_wave_flow_keyed`）漏搬、目标端引用静默变空。`sync_qinglan.py` 已加 GUID 完整性扫描：暂存场景引用的资产若目标端缺失则按 GUID 补拷。已验证：补齐后招手帧 192/192 加载，此前误拷的旧文件夹已清理。

## 正式工程 6000.6 环境修复记录（2026-12-15，已验证）

正式工程在 Unity 6000.6.10f1 打开时连续卡编译错误，逐一修复后零错误、A01 Play 挥手链验证通过：

1. **URP 未安装**：manifest 补 `com.unity.render-pipelines.universal 17.6.0`（6000.6 内置版本）；菜单 `GuilinEye > QingLan > 应用 URP 管线设置` 已把 `Assets/Settings/PC_RPAsset` 挂为项目管线。不装 URP 时 Crest/Framework ShaderGraph 报错（截图那 14 个红字）。
2. **缺模块**：manifest 补 `com.unity.modules.director / terrain / terrainphysics / particlesystem / wind`（均为 1.0.0）。缺 director 时 Crest 的 `PlayableDirector` 报错；缺 terrain 时 SkyMaster 的 `SeasonalTerrainSKYMASTER` 报错。
3. **Crest 6000.6 兼容垫片**：`ProfilingSample` 类型在 6000.6 被移除，`LodDataMgrShadow.cs` 内加了同名 shim（BeginSample/EndSample）。`sync_qinglan.py` 每次同步后自动重打此补丁，不要手动删。
4. **Pipeline 包**：正式工程已装 `com.unity.pipeline 1.1.0`（供 CLI 驱动编辑器验证用；如需保持工程干净可后续移除，移除前先确认不再需要 agent 驱动）。
5. 验证：Console 零错误（仅剩既有过时 API 警告）；A01 场景 18 根物体、0 缺失脚本；Play 按 `1`（Mock S3 presence）→ 0.25s 排队、~4s 船夫起挥；截图无粉屏。验证截图用后即删，未留工程内文件。

## exe 打包无波纹修复（2026-12-16）

- 症状：编辑器 Game 视图有波纹，Player exe 水面全平、无白花。与画质等级、图形 API（编辑器与 Player 同为 D3D12）、compute 派发无关（逐项读回验证：FFT compute 输出纹理在 Player 里有数据、ShapeFFT 材质手动绘制能写入）。
- 根因：目标场景 `A01.unity` 里 `Crest.ShapeFFT` 组件的 `_weight` 被序列化为 **0**（源场景为 1，代码默认 1）。`ShapeWaves.WaveBatch.Draw` 用 `finalWeight = weight * _weight` 做门控，0 时所有动画波绘制被跳过 → 动画波/泡沫纹理全零 → 平面水。编辑器里看得到波纹，是因为关闭域重载 + 编辑模式预生成纹理掩盖了它（Play 时实际也不再更新，只是没人察觉）。
- 修复：编辑器内把 ShapeFFT `_weight` 改回 1 并保存场景（磁盘已落盘，三个 `_weight` 值现为 1.8/1.8/1，与源场景一致；SWI 的 radius/weight 未动）。`merge_qinglan_a01.py` 新增 `COMPONENT_FIELD_OVERRIDES`（ShapeFFT `_weight` 钉死为 1），以后每次合并都会重打这个补丁。
- 诊断过程留下的临时文件（`CrestPlayerDiag.cs`、测试 compute 着色器）已全部删除，正式 exe 由干净工程打包。
- 同日续查：exe 仍无撑竿/船身动态波纹（SWI）与泡沫。实测纹理读回：动画波纹理正常（74.8%），但动态波纹理全层为零、泡沫几乎为零；编辑器里动态波在 slice 1–3 累积、泡沫随之累积。根因是构建剥离了 SWI 着色器（`Crest/Inputs/Dynamic Waves/Sphere-Water Interaction`，Resources 真身 guid `2352bf438ced844418f174ea6d1e5d4d`）的**实例化变体**：全工程没有被构建引用且启用实例化的材质用它（仅 Crest-Examples 的 BoatDev 示例材质引用、且未被 A01 场景引用），运行时 `new Material(shader)` + `enableInstancing=true` 在 Player 里找不到实例化变体，`DrawMeshInstanced` 被静默跳过。修复：新增材质资产 `Assets/Resources/SWI_InstancingKeeper.mat`（SWI 着色器 + Enable Instancing，`m_EnableInstancingVariants: 1`）强制变体入构建，并把该着色器加入 `GraphicsSettings.m_AlwaysIncludedShaders`。修复后 Player 动态波/泡沫纹理数据与编辑器一致（slice1 约 13 万/3.7 万非零），exe 截图可见撑竿扰动与船尾尾迹。**该材质文件不要删**（删了实例化变体又会被剥离）；同步脚本不管理 Resources 下的该文件，不会被覆盖。
- 2026-12-16 A01 单模块面板：`ModuleHud` 对 A01 不再画调试面板，只在左上角显示小提示“空格招手”（半透明黑底白字，H 仍可隐藏）；空格在 A01 改为手动招手（`VenueBus.Publish("a01.qinglan.wave")`，绕过 90s 迎客冷却；真实 S3 presence 仍走 greet+冷却）。其他模块面板不变。实测：新 exe 内按空格，桥接日志 `S3 presence -> greet -> wave queued` 出现且船夫抬手招手帧可见。

## 全场审计与补齐记录（2026-12-19）

- 22 场景 CLI 实测（结构/Play 烟测/组合联动注入）：全部能跑通、Console 0 错误；联动 A01→A03、B03 进局、B04 落字、C03/C04/C05 事件、C01 计分、D-MASTER 同步均通。A01 真实画面仍只在 A01.unity（组合场景无青岚物体）。
- 本机 Pipeline 端口：Hyper-V 排除段 7779–7978 挡住默认 7800–7849，已在 `UserSettings/Packages/com.unity.pipeline/EditorPipelineConfig.json` 钉端口 8180（本机文件，不入库；其他机器报同错时照此处理）。
- 整点收白已实现：`ShowDirector` 整点触发 `show.hourly.breathe`，`HourlyBreathe`（Core/UI）全屏白闪 1.5s，C03 订阅后整点齐放清零并发计数。
- B01 T2 掠过判定已补：相邻点 dt 0.03–0.6s、速度 ≥600mm/s、主轴方向占优、1.5s 防重复；无定位事件降级为旧行为。
- A02 定版（业主确认）：实体拱门对位保留，视频舞台内嵌拱洞并跟 A01-STAR 时钟。实现：四层帧序列收进 `ArchVideoInset`（中心 3.1,1.0，缩放 0.1875）贴合拱洞 2200×2000；新增石框面 `ArchFrame`（Materials/ArchFrame.png）与拱顶月面（秋月段亮起）；`A02FrameSequencer.timeSource` 接模块 ShowClock；L0 背景绿边裁切为 `ArchBgCrop.png`（原图不动）；L1–L3 换标准 Sprite 透明材质 `A02_SpriteAlpha`（BlackKey 材质保留给视频路线）。注意：重跑 `GuilinEye/A02/Build Video Stage` 菜单会重置舞台根变换并冲掉内嵌布局，跑前先备份场景。组合 Entrance 场景暂无内嵌组（回退占位面），预制体化待整合阶段。
- A03 合并A04（2026-12-19，业主确认）：A04 模块撤销——`installations.json` 删除 A04 条目、`schedule.json` 删除 A04-LOOP、删除 A04Installation.cs/A04.unity，双份配置同步且 `validate_config.py` 通过（模块数 17）；`ConfigDatabase` 模块数校验同步改 17。A03 增加 T1 `a04.presence` 交互：`A03Installation` 新增水墨剪影小样古人（运行时生成的作揖/招手/行走两帧，`AncientFigure`，替换正式素材时换生成函数或赋序列帧），60s 循环路径（洞口作揖→内指→东行 1.7→3.0m→入洞淡出），入卷一程（行至来人侧后方 1.5m 招手 4s 后没入石壁，180s 冷却），S3 作揖插播保留。坐标均在 A-WALL 画布（单场景）；组合场景预制体化后同理。实测：段落姿态/路径/淡出/入卷到位均正确，Education 模块数 4（无 A04）。
- B01 混合路线（2026-12-19，业主确认）：五幕背景为程序化水墨层叠纹理（1024×512 运行时生成：天空渐变+三层山脊+雾带+水面，海底光线/隆起/洞内钟乳滴瀑/天坑光柱月/溶穿光洞为各幕母题），替换各幕占位层主纹理，段落切换逻辑不变；正式出图后替换 `MakeActTexture` 输出即可。触摸反馈已接：T1 滴落粒子、T2 气泡粒子沿掠过点 + 化学式浮字（TextMesh，3s 淡出）、T3 洞中月跟手（悬停触发、随 x 移动、松开 8s 下落淡出）、彩蛋金粒子爆发。注：AI 图片生成因账户余额不足不可用（2026-12-19 五张背景图全失败），故五幕小样走代码生成路线。
- A02 内嵌视频的 L1–L3 材质已从场景引用的 Sprite-Unlit 默认换为标准透明 Sprite 材质资产 `A02_SpriteAlpha.mat`（Frames PNG 为 RGBA 正确透明）；BlackKey 材质保留给视频双解码路线备选。
- B01 混合路线（2026-12-19，业主确认）：五幕背景为程序化水墨层叠纹理（1024×512 运行时生成：天空渐变+三层山脊+雾带+水面，海底光线/隆起/洞内滴瀑/天坑月光/溶穿光洞为各幕母题），替换各幕占位层主纹理，段落切换逻辑不变；正式出图后替换 `MakeActTexture` 输出即可。触摸反馈已接：T1 滴落粒子、T2 气泡粒子沿掠过点 + 化学式浮字（TextMesh，3s 淡出）、T3 洞中月跟手（悬停触发、随 x 移动、松开 8s 下落淡出）、彩蛋金粒子爆发。注：AI 图片生成因账户余额不足不可用（2026-12-19 五张背景图全失败），故五幕小样走代码生成路线。
- B02 帧序列长卷（2026-12-19，业主确认；素材待您方管线出图）：长卷层按五段切换程序化小样纹理（米粉摊蒸汽/桂剧戏牌/团扇铺白墙圆扇/油茶火塘/天琴竹林，均含山水底）；世界名称牌（TextMesh 三行：名称/级别年份/一句简介，文案为公开资料起草待终审）悬停 0.8s 弹出 6s 收起；再次悬停触发特写（纹理推近聚焦热点，11s 后回落）。正式帧序列到位后替换 `MakeScrollTexture` 输出，段落/悬停/特写逻辑不变。实测：名称牌三行正确显示、特写缩放 0.53 生效。
- B03 笔墨官司（2026-12-19，业主定版四口径：显字第 30s 起 / 只有双钩+10·压制+5·半字 0（无碑压与完成分）/ 结局文案「名字争了 800 年，月还是那个月」/ 拓片每满 50 局）：待机石壁程序化纹理（拓本印迹+水痕）+ 三幕竖排字三级显字（凿痕影→填墨→金边，30/45/65s 进程，凿石声 stone×3 + 落墨磬 bell，幕末 6s 拉远淡出）+ 陆游幕小舟 + 左右引导字（仅待机）；进局手贴 3s（配置 hold=3，双份已同步）、4s 切换（意向分界线、石刻层降至 0.1 保留肌理）；单人倒计时 10s 无人加入则范成大虚影上场（三档随机速度 + 25% 失误）；选字（每队 6 件 DOCX 清单按触点格选定，NPC 固定 B1「月」）；书写 90s 只认落点+手势方向（八方向映射字形，路径 ≥250mm 成字、不足成半字）；字块中线碰撞（同字双钩双方 +10、异字篆>隶>行压碎胜方推进计 +5 到边、等重两败）；三局两胜，胜方题眼字落题名石累积；满 50 局生成《观众题名拓片》推送 venue-api 新增接口 `POST /api/v1/b03/rubbings` + `GET .../latest`（已本地实测存取），H5 新增 `web/h5/rubbing/` 查看页；终局「水月」合成 + 金粉粒子 + 文案，1.2s 回石刻接续待机相位。实测全链：显字三级、进局、倒计时、NPC、选字、落字、双钩 +10/+10、压制 +5、满 50 局拓片卡显示、题名石 +1。注：12 件石刻原文 7 件仍待文保核定（题眼字已按 DOCX 表填入，待核项在选字标签中可见）。
- B04 诗词飞花（2026-12-19，业主确认）：底图「江岸·收束」程序化长卷（1024×512 无缝横移：晨空/远近山脊/江面反光/石板路/周期檐影暖灯，`MakeRiverbankTexture`），120s 级慢速横移；二期落字为世界文字缓落定格（1.4s 落定、25s 后 5s 内风化淡出、残影上限 12 最旧先退场），与后端 dropChar 事件链对接。实测：横移偏移递增、连发 14 字后残影封顶 12。
- C01 灵象积分赛（2026-12-19，业主确认：程序化粒子象 + 本地全规则/本机榜）：90 粒粒子象沿墙游走（轮廓多边形采样+呼吸微动+自动漫步），手势带坐标时朝远离手的方向驱赶（追及触碰 <0.42m +10）、无坐标时朝花环方向推；花环（程序化花圈纹理）在右侧，象入 0.5m 内 +30 并重置到起点；连击 ≥3 翻倍；结算段把本局分并入本机 Top5（PlayerPrefs `c01.top5`）并显示世界文字榜。实测：触碰 +10、入环 +30（本局 40）、结算榜显示与持久化正常。
- C02 山河体感三关（2026-12-19，业主确认：程序化小样 + count/手势协作判定 + 本机今日最佳）：背景天空/江面/雨幕三层程序化纹理（程序化象鼻山剪影、两片云左右分开、3 块奇石），第一关拨云 4 次手势云散显山（10s 内 100 / 20s 80 / 30s 60 / 40s 40）、第二关划江 3 块石（近点或顺次揭示，30s 内 100 否则 60）、第三关唤雨 3 个不同 trackingId 或 count≥3 触发雨幕粒子（100）；三关全过“山水行者”，总用时存 PlayerPrefs `c02.best.<yyyyMMdd>`（今日最佳，新纪录提示）；顶部横幅实时显示进度/倒计时/协作人数；结算板居中显示。实测：三关全 100 分、总分 300、board 显示“山水行者！/总分 300 分/今日最佳 4.2s（新纪录）”、prefs 已存。
- C03 祈愿河灯（2026-12-19，业主确认：程序化三层+河灯精灵+集月与齐放）：整面三层纹理（活字壁 2.2—3.0 灰石凿格/江面 0.9—2.2 青绿波纹/码头 0.6—0.9 石阶竹筏，0—0.6 安全带无元素）；c03.wish 并发 12 盏（精灵自码头待放 → 20—28s 升到江面 → 顺江漂流 → 95s 后淡出），第 13 起排队日志；每愿在活字壁落一字（30s 保持→20s 风化为淡痕→58s 清除）；每 30 分钟（系统时钟槽位切换）河灯汇向江心成直径约 0.8m 水中月（y=1.0 不压安全带），整点 `show.hourly.breathe` 时升空天灯并清空、月淡出（无灯时放 3 盏示意）。实测：14 愿封顶 12、集月 3.7s 后月 alpha 1.0 灯 0、齐放后灯清空月淡出。
- C04 千人共绘（2026-12-19，业主确认：程序化画作小样+窗口开关+收拢轮换）：东墙主体层（0.9—3.0m，18 格 6×3 每格 800×600mm）程序化网格长卷背景；c04.work 事件逐幅生成抽象笔触画作小样（4 类画纸：水月洞/卷轴/小象/自由，种子含落款红印）、填入格位并落款（昵称+编号，1.2s 上浮淡入）；窗口 t<720s/1800s 时接管主体层（alpha 渐变 1.2s 开关），其余时段透明回落祈愿；每 300s 触发收拢 8s（18 格向中心收拢缩至 0.55 再回位，同时右移轮换一格）；每日 500 幅上限日志。实测：20 幅填满 18 格、窗口关/开 alpha 1→0→1、收拢中位置向中心偏移并在 8s 后归位。
- C05 文创取件（2026-12-19，业主确认：程序化小样 + 三态全做）：纹样凸版区 1200×900（2.3—3.5m × 1.8—2.7m）：2×2 四纹样（团扇纹/石刻题眼字/灵象/江纹）程序化绘制与名称；印章位 900×900（4.9—5.8m × 0—0.9m）三态：待选（QR 示意 + “扫码取一件”+ 商品行）、确认（“确认纹样”+ 选中纹样放大染色，按段内次数演示选款）、成印（印纹缩为朱红印章 + 取货码停留 60s + “馆外打印点凭码取件”）；c05.order 事件按 code 哈希分配纹样/颜色/尺寸并进入成印。实测：待选/确认/成印切换、取货码 593081 显示、60s 过期回待选均正常。
- D01 四季（2026-12-19，业主确认：程序化小样 + zoneId/坐标降级判定）：南北长墙四季程序化纹理（春/夏/秋/冬四张，段内 28.5—31.5s 春→夏、88.5—91.5s 夏→秋 3s 交叉溶解）；地面九块程序化江水底图（Canvas_D-FLOOR 13×8m，淡分格线）；踩踏事件按 zoneId(F1—F9) 或坐标生成同心涟漪（块中心兜底，最多 3 块同时高亮，1.8s 无事件淡出），同块连续 presence（间隔 <1.6s，覆盖 1Hz 红外）累计 ≥3s 花叶聚于脚边（8 片，聚到半径 800mm）。实测：季节切换 spring/summer/autumn、F1 3.7s petalsShown=True、3 块封顶（第 4 块被忽略）、地面江水存在。
- D02 花境（2026-12-19，按推荐实现）：南北墙花海程序化长卷；地面花田（中央通行带+两侧花海）；踩踏按 zoneId/坐标生花（以点为中心扩散 600mm，每丛 7 朵，最多 12 丛，7s 淡出）；presence count≥3 触发跳跃花爆（26 粒子上升光点）+ 2s 后回聚成 0.9 半径花丛。实测：step blooms=1、jump bursts=1 regrows=1、2s 后 blooms=2。
- D03 月升（2026-12-19，按推荐实现）：南北墙夜空程序化纹理+满月精灵（2m，亮度 60%，升至 100%）；地面夜水+水中月影椭圆；踩踏月影 alpha 降 0.22 并抖动 + 涟漪扩散（抬脚/超时后回 1.0 并记录“抬脚：月影又合”）；三人同踩（count≥3 或 2.5s 内 3 块 zone 有人）触发 8s 内月升 +1m（墙高 1/3）。实测：3 脚 boosted、8.6s 后 moonY 0.95→1.95、抬脚后 feet=0 alpha=1.0。
- D04 山生（2026-12-19，按推荐实现）：墙面漓江山水+象鼻山壁画（程序化）、地面江面程序化纹理；踩踏（zoneId/坐标）生成 1.4m 发光水线（方向按块索引）、花苞顺水线升至 400mm，10s 内水线淡出合拢；九块同时有活水线（10s 内）时壁画亮度提升 4s 并记录“九块同踩：江面完整、象身光粒全亮”。实测：9 块 lines=9、budY=0.40、glow 生效、11.3s 后 lines=0。
- D05 群蝶（2026-12-19，按推荐实现）：墙面月夜蝶道程序化纹理（花丛+荧光路径+蝶点），地面落花光斑纹理；踩踏（zoneId/坐标）生成 3—5 只蝶绕人成环（自 0.15m 升至 1.2m 半径、0.65rad/s 正反交替盘旋、振翅缩放），最多 3 环（第 4 次被忽略），24s 后 3s 淡出并释放环位。实测：首踏 5 只、2.2s 半径 1.20m、4 次事件后 rings=3。
- 组合场景 Entrance 整合（2026-12-20）：新建预制体 `Assets/_Project/Modules/A01/Prefabs/A01_QingLanStage.prefab`（A01 场景 14 个青岚根物体：Main Camera/QingLanOceanRoot/Directional Light/Layer_*/云与粒子/QingLanRaft/BoatmanRaftRoot 等，含非激活云穹与粒子 B；Main Camera depth 设 1 高于 OverviewCamera 0）与 `Assets/_Project/Modules/A02/Prefabs/A02VideoStage.prefab`；Entrance.unity 实例化两者。A02 舞台根反算变换 position=(-2.84,3.52,4.27)、scale=1.35，使 ArchFrame 世界位落在青岚画面拱洞中心 (1.35,4.87,4.00)（按 Main Camera 视口射线求交 z=4 平面），视频内嵌组随 A03 的 60s/迎客链与 A01-STAR 时钟运行。实测 Entrance Play：3 模块、QingLanRaft 与 Main Camera 在场、A02 帧序列 timeSource 已接线、屏幕截图为青岚场景 + 拱洞内嵌视频 + 古人剪影，Console 0 错误。其余组合场景（Education/Family/Hall）此前已回归，不受影响。


## 四项总要求落地与全场景测试（2026-12-20）

1. **代码示意与交互审计**：复核 17 个模块全部为程序化代码示意（A02 拱门另保留物理拱框/内嵌媒体；A01 保留青岚场景）。逐模块用测试台触发全部交互并截图核对可见反馈；顺带修复交互中暴露的粒子系统断言：`B01Installation.SpawnBurst`、`B03Installation.SpawnGoldBurst`、`D02Installation.SpawnBurst` 在设 `main.duration` 前先 `ps.Stop(true, StopEmittingAndClear)`；B01 T2 化学式文字缩小并夹在版面可见范围（`fontSize 64 / characterSize 0.024`、x∈[2.2,4.25]m、y∈[1.8,2.6]m），不再被裁出画面。
2. **正式版分辨率**：
   - `Integration/ProjectionRig.cs`：删除 `previewMaxWidth=960` 降采样，24 路通道 RT 一律按 `config/canvas.json#channels[].output` 正式上屏分辨率创建（B1/B2 5333×3000、P1–P7 5800×3260、P8–P16 5882×3309，合计 452,973,842 像素）；为防 24 路 4K 同时渲染拖慢编辑器，通道相机常驻关闭，`Update` 每帧手动轮流渲染 `previewRendersPerFrame=1` 路（B01 单场景 FPS 24→67+）。
   - 新增 `Core/Rendering/OfficialResolution.cs`：只从 `canvas.json`/`quality.json` 取正式分辨率；`VenueBootstrap.Start` 在 Player 中按当前场景模块调用 `ApplyPlayerResolution`（FullScreenWindow / native，正式显示器即 1:1；`-windowed` 可临时保留开发窗口）；`BuildVenuePlayer` 默认分辨率改为 T2 正式输出 5800×3260、`FullScreenWindow`、`defaultIsNativeResolution=true`；`ProjectSettings.asset` 同步 `defaultScreenWidth 5800 / defaultScreenHeight 3260 / fullscreenMode 1 / defaultIsNativeResolution 1`。
   - `A02VideoStageBuilder` 视频 RT 改用 A-WALL 正式输出 5333×3000；新增 A02 内嵌视频 RT 也为 5333×3000；摄像头源为硬件原生 1920×1080（ASUS FHD webcam 上限）。
3. **视频替换（摄像头优先）**：新增 `Modules/A02/Scripts/A02ArchMedia.cs`，在 `A02Installation` 接入 `ArchVideoInset`：默认 Auto 优先实时摄像头 `WebCamTexture`（1920×1080，ASUS FHD webcam，可见其画面替代视频）；无摄像头/失败回退合成视频 mp4（`Assets/StreamingAssets/Videos/A02_stage.mp4`，由 `build/A02/A02_composite_720p.mp4` 拷入，VideoPlayer→5333×3000 RT，跟随 A01-STAR 时钟暂停/跳段纠偏）；再无则回退原四层帧序列。支持 `-a02source camera|video|frames|auto` 与总线 `a02.source.camera/video/frames/auto`；测试台 A02 提供 4 个媒体源按钮。A02 单场景与 Entrance 预制体实例均验证切换正常、Console 0 错误。
4. **统一测试台（控制与软件分离）**：新增 `Core/UI/TestDeckHud.cs` 取代旧 `ModuleHud/VenueHud/MockInput` 自动装配（旧类保留但检测到测试台自动停用/让位）。所有触发只走真实事件链 `SensorHub.Emit → InstallationBase.OnSensor → 模块` 或 `VenueBus.Publish → 模块订阅`，不直接改模块私有状态。屏幕面板：模块状态/时钟/段按钮/时间滑块/定位本段/整点收白/暂停/上下段/归零/重载/场景切换；每个模块的交互触发按钮（2 列可滚动，1–9 快捷键）：A01 迎客+招手、A03 迎客+入卷、B01 T1 长按/T2 掠过/T3 悬停/三人彩蛋、B02 五热点悬停（名称牌/特写交替）、B03 T5/T6/T7/T8 长按、双人同时入场、双人选字、双方书写/写满/拓片测试、B04 落字+连落 12、C01 驱动灵象、C02 拨云/划江/唤雨、C03 放灯/连放 13/整点齐放、C04 投画/批量 18/窗口内外/收拢轮换、C05 下单成印/确认/待选、D01–D05 九区踩踏/站定/三人同踩/九块 allNine/全部抬脚等。鼠标雷达模拟：面板内雷达选区地图 + 场景画面上叠加选区框，`F9` 开关；鼠标左键按下 = 持续 `point/gesture/presence`（长按/悬停/站立由按住自然形成），拖动 = 掠过/书写，松开 = `leave`；每次按压使用新 `trackingId` 可模拟多人协作。A01 单场景默认仍只显示“空格招手 · F8 测试台”，F8 展开完整测试台；Release 下 F8 也可唤出。修复 `VenueSmokeTest`/`SceneBootstrapper`/`BuildVenuePlayer` 中 A04 撤销后的旧数量（模块 17、时间轴 14、场景阈值 21）。
   - 实测：单模块 17 场景 + 组合 Entrance/Education/Family/Hall 全部 Play 通过，测试台动作/反射状态校验通过，`tools/validate_config.py` → CONFIG OK，Unity 冒烟 `SMOKE OK`（errors=0），D02 复测 Console 0 错误，B03 全流程（含 T8 入局倒计时、第 50 局拓片文案）通过，C01 雷达映射 `MapToMm`/`TrySceneToCanvasMm` 误差 0.00 且按压计分生效。重新构建 `build/A01/A01.exe`（result=Succeeded errors=0），窗口/原生全屏两种启动冒烟日志确认 `[Resolution] 正式版输出请求 5333×3000` 与 `[BP-01] 24 路正式分辨率 RT`。
   - 说明：Editor Game 视图窗口分辨率由编辑器面板决定；正式分辨率已落实到通道 RT、A02 视频 RT、Player 设置与 Player 运行输出。A02 摄像头画面受硬件上限 1920×1080。
