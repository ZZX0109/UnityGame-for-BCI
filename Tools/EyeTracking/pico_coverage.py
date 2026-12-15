"""Build an evidence checklist. Do not infer device acceptance from a CSV label."""
import argparse
from pathlib import Path
from analyze_gaze import read_file


def evidence(parts):
    full = [x for x in parts if x['source']=='OpenXREye' and x.get('valid_segment')
            and x['updates']['count'] >= 10 and x['updates']['hz'] is not None and (x['valid_fraction'] or 0)>0]
    nine = [x for x in full if x['task']=='NinePoints' and x['full_nine'] and x['evaluable']]
    retries = sum(x['source']=='OpenXREye' and x['task']=='NinePoints' and x.get('valid_segment') and x.get('retry') and x['evaluable']
                  for x in parts)
    motion = [(float(x['last_result']['head_range_deg']),float(x['last_result']['eye_in_head_deg']))
              for x in nine if x['last_result'].get('head_range_deg') and x['last_result'].get('eye_in_head_deg')]
    distances = {k for k in (1.2,1.8,2.4) for x in nine if abs(float(x['options'].get('board_m',0))-k)<.1}
    completed = [x for x in full if x['evaluable']]
    paths = {x['task'] for x in completed if x['task'].startswith('Pursuit/') and x['last_result'].get('lag_s')}
    def confirmed(mode):
        return [r for x in completed if x['task']=='Selection' and x['options'].get('mode')==mode
                for r in x['coordination']['events'] if r['event']=='select' and 'correct=True' in r['result']]
    def hands(mode):
        return sorted({r['side'] for r in confirmed(mode) if r['source']=='XR_HANDS' and r['side']})
    return [
        ('授权与采集',f'{len(full)} 段有效来源记录，另核对设备权限与本机来源'),
        ('系统校准','人工确认是否成功完成系统校准并返回应用'),
        ('头固定与眼独立运动',f'{sum(h<=5 and e>=10 for h,e in motion)} 段符合初筛，需复核逐点方向'),
        ('九点质量',f'{len(nine)} 段覆盖九区，独立可评估补测 {retries} 段，另查每区误差和有效率'),
        ('三档距离',f'{len(distances)} / 3 档有九区数据'),
        ('转头保持注视','检查指定头动对照段的原始方向与头部相对方向'),
        ('中断恢复',f"{sum(len(x['recoveries_s']) for x in full)} 次恢复，需查是否误选"),
        ('动态追踪',f'{len(paths)} / 5 类路径有可估计滞后'),
        ('视觉搜索',f"{sum(x['correct'] for x in completed if x['task']=='Search')} 次正确"),
        ('停留选择',f"{len(confirmed('Dwell'))} 次正确，复核取消和单次触发"),
        ('远场捏合','正确确认的手侧 '+(', '.join(hands('Pinch')) or '暂无')),
        ('近场双手交替','正确确认的手侧 '+(', '.join(hands('NearPinch')) or '暂无')),
    ]


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    folder=parser.parse_args().folder
    if not folder.is_dir():
        parser.error("Please provide a directory containing Eye Lab CSV files")
    parts=[x for path in sorted(folder.glob('*.csv')) for x in read_file(path)]
    result=['# PICO 采集覆盖检查','',f'共读取 {len(parts)} 段。正式统计要求开始与结束配对，任务和来源一致，含有效帧和至少 10 次递增且时钟可用的 OpenXREye 更新。任务须自然结束，九点须有明确计划、有效距离和完整覆盖。单独列出的补测按其计划判断，不设全程 10 次门槛。缺少合格段时请先检查来源。所有条目均需复核，程序不做真机验收。','']
    result.extend(f'{n}. **{name}**　{line}' for n,(name,line) in enumerate(evidence(parts),1))
    output=folder/'pico_coverage.md'
    output.write_text('\n'.join(result)+'\n',encoding='utf-8')
    print(output)


if __name__=='__main__':
    main()
