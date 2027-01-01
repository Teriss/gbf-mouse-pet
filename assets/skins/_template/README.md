# VikalaTrail 皮肤包扩展模板

要新增任何角色或皮肤（无需修改任何代码），只需按以下结构新建一个文件夹：

- 内置皮肤目录：`assets/skins/<皮肤ID>/`
- 用户自定义皮肤目录：`%LOCALAPPDATA%\VikalaTrail\skins\<皮肤ID>\`

（以 `_` 开头的文件夹如 `_template` 会被自动忽略。）

## 目录结构

```text
<皮肤ID>/
  skin.json          # 皮肤配置（参考本目录 skin.json.example）
  icon.png           # 可选，128x128 头像（省略时自动取 wait/frame_000.png）
  wait/              # 待机（建议含眨眼、小动作）
  walk/              # 慢走循环（建议 8 帧）
  run/               # 疾跑循环（建议 8 帧）
  jump_up/           # 左键跳跃起跳帧
  jump_land/         # 左键跳跃落地缓冲帧
  grab/              # 长按拖拽拎起（建议 2 帧）
  dizzy/             # 画圈转晕（建议 4 帧）
  sleep/             # 静止打盹（单帧最稳，程序自带呼吸与睡泡）
  summon_mouse/      # 右键专属技能（鼠标移动时不打断，持续跟随位移）
  cotton_spin/       # 滚轮 360° 转圈（建议 8 方向 45° 步进）
  curious/           # 可选：待机小动作（缺失时自动回退 wait）
  cheer_hop/         # 可选：待机小蹦跳（缺失时自动回退 wait）
  happy_dance/       # 可选：双击欢呼动作（缺失时自动回退 wait）
```

每个动作目录下放置按顺序命名的透明 PNG：`frame_000.png`, `frame_001.png`, ...，统一画布尺寸与脚底锚点（`canvasW × canvasH`, `originX`, `originY`）。

放好文件夹后，在主程序左上角皮肤菜单中点击 **刷新皮肤** 即可立即热切换。
