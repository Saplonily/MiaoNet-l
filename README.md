# MiaoNet

CelesteNet 的一个重写, 以期望应对数以百计的蔚蓝联机玩家.  
称为 MiaoNet, 在可能与之前基于 CelesteNet 的 Miao.CelesteNet(也可能被称为 MiaoNet) 混淆时可以使用 MiaoNet+ 进行区分.  
目前该项目仍在早期的开发中(如你所见目前分支名也叫 `wip`). 尽管已经有了部分对外接口, 但仍然不太推荐过早去依赖它, 因为它仍然不稳定, 随时可能会进行破坏性更改.  

## 项目

有关项目结构和环境配置的内容可以参考 [docs/project.md](./docs/project.md).  
有关允许第三方 Mod 通过 MiaoNet 发送自定义数据的 `NetMod` API，可以参考 [docs/netmod.md](./docs/netmod.md).

## 服务端 HTTP 接口与管理后台

[服务端 HTTP 接口](./source/MiaoNet.Server/Http/doc.md)默认只监听 `http://localhost:21474/`。`/status` 和 `/metrics` 公开可读。部署时请设置 `MiaoServer:Http:ApiToken`，并限制管理接口的访问范围。

在 `MiaoServer:Http:AdminPanel` 中启用并配置论坛 OAuth 后，从 `/admin/login` 登录，可查看玩家、聊天、日志与指标，发送公告、踢出并临时冻结玩家，以及实时调整玩家发帧频率（TickRate）。

## LICENSE

本项目部分借鉴了 [CelesteNet](https://github.com/0x0ade/CelesteNet)([MIT](https://github.com/0x0ade/CelesteNet/blob/e962823cf9666024fd255db9cb5d72a3a5c4d7c6/LICENSE))
的一些实现, 约定, 以及使用了一些[图片资源](./source/MiaoNet.Client/ModFolder/Graphics/Atlases/Gui/miaonet).

MiaoNet Web 的 Flarum 主题参考了来自[蔚蓝 MiaoNet 论坛](https://bbs.celemiao.com/)的样式(也即 Flarum 的默认样式).

## Credits

- sky scale: 绘制了直播模式以及合影模式的图标(`live_mode.png`, `group_photo_mode.png`)
- OOBE 的内容来自 MiaoNet 论坛 [Dilant](https://bbs.celemiao.com/u/Dilant)  的帖子[蔚蓝 MiaoNet 群服联机上手指南](https://bbs.celemiao.com/d/531-wei-lan-miaonet-qun-fu-lian-ji-shang-shou-zhi-nan)。