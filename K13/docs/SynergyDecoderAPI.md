# 20 通道协同解码

冻结 JSON 使用 `neuralife.hand-synergy-basis/v1`。基包含 20 通道均值、正交分量、每分量的正尺度、拟合和来源元数据。配置载入时校验格式、秩、维度、正交性及数值范围。无需 Unity 内训练和矩阵库。C# 和 H15 Python 都允许较短向量按零补齐，超秩、非有限、无效 authority 或不能表示为有限 float 的分量输出均拒绝。

- `UserOnly`，带均值解码后投影至 0–1，来源 MODEL_PREDICTION。
- `AssistanceCommand`，不含均值的有符号控制增量，仲裁前保留原值，来源 ASSISTANCE_COMMAND。
- `FinalOutput`，投影后的 `UserOnly + authority * AssistanceCommand`，来源 FINAL_OUTPUT。
- `CounterfactualNoAssistance`，沿用相同仲裁函数，以零 authority 复算。零权重情况下输出逐位等于有界 `UserOnly`。

调用示例。此处配置合成基仅用于离线验证。真实上游必须使用与其生成意图相匹配的冻结基。

```csharp
host.ConfigureIntent(Resources.Load<TextAsset>("Control/H15SyntheticBasis"));
if (host.TrySubmitIntent(SeatedHandSide.Left, sequence, userIntent, assistIntent,
                         authority: 0.25f, out var result))
{
    Debug.Log(result.IsSyntheticBasis);
}
```

在 Unity 主线程提交，每侧使用从 1 起递增的序号。重复/过旧序号被拒绝。权重由调用方明确给出。停止输入时用 `ClearIntent(side)` 立即撤销该侧显示候选，或者让 250 ms 租期到期。换来源时重新配置适用基。

脱离场景时可以用 `new HandSynergyDecoder(HandSynergyBasis.Load(asset))` 及其 `Decode` 读取四路数据。集成环境的骨骼写入通过现有 HandInputRouter。

## 合成基复算

```powershell
python -B K13/tools/FreezeSynergyFixture.py <BCI-Game-repository-path>
```

生成器加载 BCI-Game 提交 `c7c11610d700d016c75538e37550311d7448cb5e` 的 H15 实现，从 200 个确定性合成样本拟合秩 4 基，生成 Unity TextAsset 和 4 个四路数值对照案例。冻结文件带来源 SHA256 和合成标记。
