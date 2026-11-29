# 精灵组件对比场景

在 Unity 6.3 的 Package Manager 中导入 FastGUI 的 **Sprite Component Comparison** 样例，打开 `FastSpriteComponentComparison.unity` 后按 Play。场景会选择 **1280×960 固定分辨率**，自动跑完原生和 FastGUI 两版，最后显示对照图和结果表。选择负载和回放帧即可查看同一时刻的两张图。原始 PNG 均为 1280×960。

需要测独立 Player 时，使用 **FastGUI → Benchmark → Build Sprite Component Comparison (Windows)**，再双击项目下的 `Output/SpriteComponentComparison/RunComparison.cmd`。启动文件会用本次实测的窗口参数运行 Player。构建只包含这个场景，使用 Development Player 提供逐帧 GC 计数器。

要复现本次 Windows 测量，可在项目根目录的 PowerShell 运行下面这条命令。它使用 D3D11 的 BitBlt 窗口呈现方式，把结果写入项目的 `Output` 目录。完成后可以在窗口里切换回放帧。

```powershell
.\Output\SpriteComponentComparison\Player\FastSpriteComparison.exe -force-d3d11 -force-d3d11-bitblt-model -spriteCompareOutput "$PWD\Output\SpriteComponentComparison\Runs"
```

## 默认负载

场景从层级中的原生和 FastGUI 模板各创建一组 60×40 的精灵。两组引用 `RotorAtlas.png` 中相同的 8 个动画 Sprite 和 1 个遮罩 Sprite，相机、缩放、起始相位、翻转和每帧运动一致。每个精灵每 4 个模拟帧换一次图，2,400 个精灵在同一帧集中更新。

| 负载 | 动画精灵 | 移动遮罩 | 按帧更新的多边形碰撞体 |
| --- | ---: | ---: | ---: |
| Animation | 2,400 | 0 | 0 |
| AnimationMask | 2,400 | 24 | 0 |
| AnimationCollider | 2,400 | 0 | 2,400 |
| Combined | 2,400 | 24 | 2,400 |

原生组使用 `SpriteRenderer`、`SpriteMask`、`PolygonCollider2D` 和集中驱动的轻量序列帧脚本。FastGUI 组使用 `FastSpriteRenderer`、`FastSpriteAnimator`、`FastSpriteMask` 以及启用了 `FastSpriteTriggerWorld2D` 的 `FastSpriteCollider2D`。启用碰撞时，每个 FastGUI 精灵都自动复用原有的 `PolygonCollider2D`。两个独立的物理世界分别使用 `Physics2D` 和 Unity 6.3 的 `LowLevelPhysics2D`，均为每个精灵创建一个独立的运动学触发体。FastGUI 换图时同步写入 Unity 按相同导入轮廓生成的凸形状。两组都覆盖遮罩内显和外显，每个模拟帧在动画应用后执行一次 2D 物理步进。场景中精灵彼此分开。

## 采样和结果

- 采样开始前，在独立的高速世界用真实接触检查双方的私有 `OnTriggerEnter2D` 和 `OnTriggerExit2D`。探针检查回调是否收到自动复用的原 Collider、禁用的脚本是否能接收回调，以及同一刚体的两个形状是否只触发一次。通过结果写入 `run.txt`。
- 模拟时间固定为每帧 1/60 秒。整帧耗时取连续帧在同一执行位置的实际经过时间，包含动画、物理、渲染和等待。每段预热 120 帧，随后记录 240 帧，共 4 轮。每轮只启用一组，下一轮交换两组顺序。
- 同一帧同时测量开始更新精灵到相机 `onPostRender` 回调的主线程经过时间，覆盖换帧、遮罩、轮廓更新、物理步进和相机提交。此区间在窗口显示该帧前结束。可用 `frames.csv` 的模拟帧号筛出被 4 整除的集中换帧。
- 画面对比使用单独的回放。第 1、4、33、96 帧直接读取正常相机渲染到带模板缓冲的目标图像并比较 RGB 像素。碰撞的两种负载在每个集中换图帧、物理步进前验证全部精灵的实际动画帧、物理查询与 Unity 输出的凸形状。顶点和半径按 0.0001 Unity 单位比较。
- 计时开始前用已知大小的内存分配校验 GC 计数器。采样时关闭结果面板，截图、读回、路径核验、文件写入和主动垃圾回收均在采样区间之外。每段采样还有相机实际绘制次数和物理步数校验。
- 编辑器结果写入项目 `Output/SpriteComponentComparison/Runs`，独立 Player 默认写入 `Application.persistentDataPath/SpriteComponentComparison`。结果页的 **Open results folder** 可打开本轮目录。命令行可用 `-spriteCompareOutput "<目录>"` 指定结果根目录，`-spriteCompareQuit` 在导出后退出。

| 文件 | 内容 |
| --- | --- |
| `summary.csv` | 整帧和更新至相机回调两组耗时各自的中位数、P95（均取四轮中位数），每帧平均和峰值 GC 分配、回收次数 |
| `rounds.csv` | 每一轮的配对顺序、实际后端、精灵数量、有效帧数、帧耗时、GC 和末帧状态摘要 |
| `frames.csv` | 模拟帧号、两组帧耗时、同步变换及物理步进耗时、托管分配字节数、回收次数和绘制调用数。当前平台没有绘制计数器时记录 -1 |
| `visual.csv` | 每对图的可见像素、不相同像素、最大 RGB 通道差、平均通道差、路径数量及两边状态摘要 |
| `collision-swaps.csv` | 每个集中换图帧在物理步进前的碰撞轮廓数及两侧状态摘要 |
| `run.txt` | 实际平台、图形 API、CPU、GPU、分辨率和采样配置 |
