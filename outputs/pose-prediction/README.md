# Astra 短时三维姿态预测

Unity 在每个身体包到达时更新一次 19 关节分层流形滤波器（现已正式集成 `DCT-Manifold-siMLPe` 神经网络预测器与生物力学 $S^2$ 回退链路）。`AstraSkeletonReceiver` 启动时自动加载打包于 `Resources/DollFight/PosePrediction/pose-mlp.bytes` 的 4.1 KB 权重，8 帧预热后在 `Observe` 中以零 GC 分配运行前向推理；手势识别使用包时刻滤波姿态，遮挡期与帧间前瞻采样（上限 80 mm）连续融合 `DCT-Manifold-siMLPe` 预测并保持生理骨长与肘膝弯曲平面约束；权重缺失或关闭开关时自动无痛回退至纯生物力学 $S^2$ 估计器。

配对的 UVC、深度和身体流可额外提供肘、膝和踝的 RGB 射线，以及手腕掌根实测深度（首次接管要求与预测腕相距小于 180 mm）。重定向层配合有角速度门限的四元数 One-Euro 滤波与躯干侧身退化保护。[实时估计器](../../unity/Assets/AstraUnity/Runtime/AstraPoseEstimator.cs) · [流形预测器](../../unity/Assets/AstraUnity/Runtime/PoseResidualMlp.cs) · [接收器](../../unity/Assets/AstraUnity/Runtime/AstraSkeletonReceiver.cs) · [重定向](../../unity/Assets/AstraUnity/Runtime/AstraBodyRetarget.cs)

## 方法体系与核心改进

针对结构光 RGB-D 传感器（$\sigma_z \propto z^2$ 深度噪声高于横向噪声）及格斗出拳“钟形速度 + 满臂展制动回撤”的非匀速物理特性，本评测对比以下短时预测方法：

1. **骨盆相对保持（`hold`）**：遮挡或外推期内冻结关节相对骨盆的末次观测坐标。
2. **运动学树球面跟随（`tree_hold`）**：沿运动学树自顶向下传递可见父关节（如肘/膝）位移，并在局部 $S^2(L)$ 球面上保持对侧对称补全后的骨长。
3. **旧版三阶卡尔曼 / 旧版欧氏残差 MLP（`legacy_kalman` / `legacy_mlp`）**：历史基线（三阶常加速度外推在高速出拳末段易过冲；无频域去噪的 11,810 参数全局欧氏 MLP 易放大 30 Hz 单帧深度散斑并在静态架势下产生姿态漂移）。
4. **新版 Unity 生物力学 $S^2$ 估计器（`kalman`）**：去除了三阶加速度过冲，引入父相对 $S^2$ 大圆测地线外推（开环转角上限 $32^\circ$）、超过 $70\%$ 肢体总长时的 Minimum-Jerk 二次方软墙阻尼制动及父关节反转制动。
5. **上下文门控等变频域流形网络（`DCT-Manifold-siMLPe` / `mlp`）**：
   - **`SO(2)` 身体航向规范化与双侧对称先验**：按双肩与双髋提取重力对齐水平航向系，消除任意站位朝向差异；对整窗未观测关节使用矢状面对称反射与重力悬垂混合先验。
   - **4 阶因果 DCT-II 频域去噪 + 无偏奇对称运动基底**：滤除结构光 Nyquist 高频散斑，采用无偏置 $\tanh(W_{\text{mot}} m)$ 奇对称映射，从代数上严格保证**任意静态三维姿态零漂移**（$f(0) \equiv 0$）。
   - **生物力学与深度各向异性门控 + 黎曼 $S^2$ 流形重建**：融合肢体伸展比、关节屈曲余弦、径向伸展趋势、结构光深度因子 $(z/2.2)^2$ 与相机光轴对齐度调制残差，并在黎曼切空间端到端反传训练后投影回精确骨长球面 $S^2(L)$。

## 零泄漏训练与 P1、P2 实测回放（661 窗口）

训练严格仅使用 10 段 CMU 动捕序列（叠加 `SO(2)` 随机航向旋转与结构光各向异性深度噪声仿真），仅用独立受试者 `76`、`88` 的 4 段 CMU 序列选取最优轮次（第 53 轮），在全部 Astra 实测集上做**零样本（Zero-Shot）**评测。

P1（219 窗口，远距高噪区）与 P2（442 窗口，黄金对战区）共 661 个窗口。每窗遮去一组腕手或膝踝最后 1–2 帧观测，不输入任何未来帧，计算骨盆相对三维欧氏误差（MPJPE，剔除骨盆）。新版估计器将遮挡肢体有效覆盖率从旧版的 `83.3%`（1077/1293）提升至 **`100%`（1293/1293）**。

| 评分范围 | 预测时长 | `hold` | `tree_hold` | 旧版三阶卡尔曼 | 新版生物力学 $S^2$ 估计器 | `legacy_mlp` | `DCT-Manifold-siMLPe` | 计分关节数 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 全身 (`body`) | 66.7 ms | 16.26 mm | **16.14 mm** | 22.23 mm* | 23.06 mm | 29.20 mm | 18.81 mm | 11480 / 11480 |
| 全身 (`body`) | 100 ms | 20.57 mm | **20.40 mm** | 27.19 mm* | 27.78 mm | 36.95 mm | 22.70 mm | 11463 / 11463 |
| 被遮挡肢体 (`masked_limb`) | 66.7 ms | 37.62 mm | **36.70 mm** | 52.31 mm* | 43.56 mm | 54.96 mm | 37.11 mm | 1293 / 1293 |
| 被遮挡肢体 (`masked_limb`) | 100 ms | 43.86 mm | **42.53 mm** | 58.35 mm* | 49.42 mm | 65.72 mm | 42.92 mm | 1283 / 1283 |
| 高速遮挡关节 ($\ge 1.35\text{ m/s}$) | 66.7 ms | **113.73 mm** | 122.90 mm | 173.48 mm* | 139.45 mm | 131.30 mm | 121.92 mm | 119 / 119 |
| 高速遮挡关节 ($\ge 1.35\text{ m/s}$) | 100 ms | **134.93 mm** | 140.18 mm | 191.51 mm* | 161.25 mm | 155.25 mm | 140.25 mm | 116 / 116 |

*\*注：旧版三阶卡尔曼在 180 ms 上限处丢弃了部分高难遮挡帧（仅覆盖 1077/1293 与 105/116）；新版在 100% 满覆盖下仍将高速出拳 100 ms 过冲误差削减了 **30.26 mm**，`DCT-Manifold-siMLPe` 相比 `legacy_mlp` 在全身、遮挡肢体与高速关节上分别降低 **38.6%**、**34.7%** 与 **9.7%** 误差。* [评分明细和输入哈希](results.json)

## 85 秒双摄实战格斗回放（`20261210-162426`，4,169 窗口）

在 85 秒真实双摄对抗录制集（P1 1,976 窗口 + P2 2,193 窗口，共 **72,715 个全身关节目标、8,201 个遮挡肢体目标、978 个高速出拳/踢击遮挡目标**）上的零样本评测结果如下：

| 评分范围 | 预测时长 | `hold` | `tree_hold` | 新版生物力学 $S^2$ 估计器 | `legacy_mlp` | `DCT-Manifold-siMLPe` | 计分关节数 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 全身 (`body`) | 66.7 ms | 25.15 mm | **24.50 mm** | 28.11 mm | 31.84 mm | 25.29 mm | 72715 / 72715 |
| 全身 (`body`) | 100 ms | 34.28 mm | 33.62 mm | 35.55 mm | 43.04 mm | **33.19 mm** | 72430 / 72430 |
| 被遮挡肢体 (`masked_limb`) | 66.7 ms | 57.88 mm | 52.08 mm | 53.41 mm | 67.25 mm | **49.35 mm** | 8201 / 8201 |
| 被遮挡肢体 (`masked_limb`) | 100 ms | 70.32 mm | 64.75 mm | 64.79 mm | 83.13 mm | **61.45 mm** | 8148 / 8148 |
| 高速遮挡出拳/踢击 ($\ge 1.35\text{ m/s}$) | 66.7 ms | 211.22 mm | 183.45 mm | 157.02 mm | 199.09 mm | **154.94 mm** | 978 / 978 |
| 高速遮挡出拳/踢击 ($\ge 1.35\text{ m/s}$) | 100 ms | 249.74 mm | 223.27 mm | **190.44 mm** | 235.49 mm | 191.38 mm | 947 / 947 |

在高频实战对抗下，`DCT-Manifold-siMLPe` 在 **100 ms 全身、66.7/100 ms 遮挡肢体、66.7 ms 高速出拳** 四项核心指标上取得全场最低误差：其中高速遮挡出拳在 66.7 ms 和 100 ms 下比 `hold` 分别大幅降低 **56.28 mm（-26.6%）** 和 **58.36 mm（-23.4%）**，新版 Unity 生物力学 $S^2$ 估计器在 100 ms 高速出拳上亦达到 **190.44 mm（-23.7%）** 的最优水平。

## 仓库 `occlusion` 合成真值长遮挡基准（25 窗口）

使用 5 mm 观测噪声和种子 42（左肘腕 1.5–2.1 s 连续 600 ms 遮挡，右膝踝 8.8–9.1 s 遮挡）：

| 评分范围 | 预测时长 | `hold` | `tree_hold` | 新版生物力学 $S^2$ 估计器 | `legacy_mlp` | `DCT-Manifold-siMLPe` | 共同计分数 / 目标数 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| 遮挡期全身 (`body_during_occlusion`) | 66.7 ms | 19.27 mm | 19.76 mm | 16.01 mm | 29.10 mm | **14.28 mm** | 378 / 400 |
| 遮挡期全身 (`body_during_occlusion`) | 100 ms | 21.45 mm | 21.95 mm | 17.88 mm | 35.03 mm | **16.63 mm** | 378 / 400 |
| 持续遮挡关节 (`masked_at_anchor_and_target`) | 66.7 ms | **96.75 mm** | 103.52 mm | 97.68 mm | 102.84 mm | 101.39 mm | 26 / 42 |
| 持续遮挡关节 (`masked_at_anchor_and_target`) | 100 ms | 118.87 mm | 125.52 mm | **117.84 mm** | 126.43 mm | 122.96 mm | 24 / 38 |
| 超 180 ms 长遮挡（窗口内有先验子集） | 66.7 ms | **127.21 mm** | 135.22 mm | 133.22 mm | 132.08 mm | 133.78 mm | 14 / 30 |
| 超 180 ms 长遮挡（窗口内有先验子集） | 100 ms | **143.75 mm** | 151.36 mm | 146.81 mm | 153.69 mm | 148.58 mm | 16 / 30 |
| 超 180 ms 全集（含整窗 8 帧零观测盲区） | 66.7 / 100 ms | 停更 (14/16) | 停更 (14/16) | 停更 (14/16) | 391.75 / 366.95 mm | **249.29 / 243.40 mm** | 30 / 30 |

新版估计器将共同可评分长遮挡目标从旧版的 `12/42`、`0/30` 扩展至全部窗口内有先验目标 `26/42`、`14/30`；对超过 8 帧历史窗（>233 ms 完全无先验）的盲区关节，`DCT-Manifold-siMLPe` 借助矢状面对称与长遮挡门控衰减将 `legacy_mlp` 的 `391.75 mm` 爆炸误差压低了 **142.46 mm（-36.4%）**，且将全 400 关节误差从 `61.69 / 66.86 mm` 减半至 **`31.11 / 33.29 mm`**。

## Unity 正式运行时集成与实测对比

`PoseResidualMlp` 已移入 `unity/Assets/AstraUnity/Runtime/PoseResidualMlp.cs`（`ScoreKalman.csproj` 直接复用该单一源码），权重同步打包至 `unity/Assets/Resources/DollFight/PosePrediction/pose-mlp.bytes`。集成后的 Unity 正式估计器 `AstraPoseEstimator(DCT-Manifold-siMLPe)` 在全量 4,855 个真实与合成窗口上的实测误差对比（单位：mm）：

| 数据集与评分范围 | 预测时长 | 纯生物力学 $S^2$ 估计器 | 集成 `AstraPoseEstimator + DCT-Manifold-siMLPe` | 离线纯 `DCT-Manifold-siMLPe` |
| --- | ---: | ---: | ---: | ---: |
| P1+P2 全身 (`body`, 661 窗) | 66.7 / 100 ms | 23.07 / 27.79 | **19.02 / 22.81** | 18.81 / 22.70 |
| P1+P2 被遮挡肢体 (`masked_limb`) | 66.7 / 100 ms | 43.57 / 49.44 | **37.45 / 43.22** | 37.11 / 42.92 |
| P1+P2 高速遮挡关节 ($\ge 1.35\text{ m/s}$) | 66.7 / 100 ms | 139.56 / 161.38 | **126.63 / 144.94** | 121.92 / 140.25 |
| 85s 双摄全身 (`body`, 4,169 窗) | 66.7 / 100 ms | 28.11 / 35.55 | **25.65 / 33.48** | 25.29 / 33.19 |
| 85s 双摄遮挡肢体 (`masked_limb`) | 66.7 / 100 ms | 53.41 / 64.79 | **50.00 / 61.93** | 49.35 / 61.45 |
| `occlusion` 合成长遮挡全身 (25 窗) | 66.7 / 100 ms | 16.01 / 17.88 | **14.28 / 16.63** | 14.28 / 16.63 |

## 模型规格与复现命令

`DCT-Manifold-siMLPe` 利用跨关节/跨坐标轴等变参数共享，仅含 **1,056 个 `float32` 参数**（权重文件仅 **4,224 字节 / 4.1 KB**，比旧版 11,810 参数模型缩小 **91%**）。C# 与 Python NumPy 在 661 个实测窗口和 2 个极端缺省边界用例上的最大逐坐标偏差仅为 **`0.000030 mm`（30 纳米）**；本机 `.NET 8` Release 预热后零 GC 分配单窗完整特征提取 + 双时点流形推理耗时约 **`0.62 ms`**（占 30 Hz 帧预算不足 1.9%）。[离线权重](pose-mlp.bin) · [Unity 打包权重](../../unity/Assets/Resources/DollFight/PosePrediction/pose-mlp.bytes) · [Unity 运行时 C# 实现](../../unity/Assets/AstraUnity/Runtime/PoseResidualMlp.cs)

```powershell
.\.venv\Scripts\python.exe tools/pose_prediction/evaluate.py
.\.venv\Scripts\python.exe tools/pose_prediction/verify_mlp.py --model outputs/pose-prediction/pose-mlp.bin
```

评分程序直接编译 Unity 运行时使用的 `AstraPoseEstimator` 与 `PoseResidualMlp` 类（支持 `-Integrated` 直接评估 Unity 正式集成链路）。[评测脚本](../../tools/pose_prediction/evaluate.py) · [一致性校验脚本](../../tools/pose_prediction/verify_mlp.py) · [Unity 运行时集成测试](../../unity/Assets/AstraUnity/Editor/AstraManifoldRuntimeIntegrationTests.cs) · [双摄实机 PlayMode 联调测试](../../unity/Assets/AstraUnity/Editor/AstraLiveCombatSelfTest.cs)
