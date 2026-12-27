# M12 抓放决策对照

在仓库根目录用 Python 3 标准库生成独立 HTML。默认读取 `Docs/R5Rehab12/IntentStudy/trials.csv.gz`，在运行命令的当前目录生成 `R5.2-Compare.html`。可用 `--input` 指定 CSV 或 CSV.GZ，用 `--output` 更改输出路径。

```sh
python3 Tools/R5Rehab12/IntentCompare/build.py --output /workspace/R5.2-Compare.html
```

打开生成的文件即可离线使用。点击组卡片切换历史复现与独立留出，直接输入种子号可跨组跳转。改善、回退按严格完成状态变化筛选，错放指任一版放好但未严格完成。点选网格或用滑块逐帧核对。历史组回退样例为 5005，独立组可查看 10250。

仅展示主实验的 `old/new × grip × fixed50 × r4/filtered`，均为合成数据。生成时检查 48 + 1,024 对种子、同一偏移、决策时钟与采纳记录。模型行保留完整离线命令，实际采纳只读取 `actions_ms`。状态与停止依据 `decisions`、`rejects` 和 `halt_ms`，停止时刻仍计入处理，之后留斜纹。参考自 5,800 ms 起留空。无外部请求，无设备接口。
