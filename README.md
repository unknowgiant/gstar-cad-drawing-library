# 浩辰 CAD 图纸库插件

浩辰 CAD（GstarCAD）辅助工具插件：图纸库管理、批量打印等。

- 源码：`work/GstarCadDrawingLibrary/`（C#，双目标编译：net48 → 浩辰 2024，net8.0-windows → 浩辰 2027）
- 构建：`build.ps1`（依赖本机浩辰安装目录与 .NET SDK 8）
- 安装：`install.bat` 自动识别本机 CAD 版本
- 使用说明：`使用说明/`（docx/pdf，由 `build_manual.py` 生成）

发布安装包不入库（见 `.gitignore`）。

## 文档批处理工作台 3.0.3

本仓库同时提供“文档批处理工作台”3.0.3 的公开下载与使用说明。安装包因体积较大，放在 GitHub Releases 和软件官网，不直接提交到源码目录。

- [Windows 安装包（GitHub Release）](https://github.com/unknowgiant/gstar-cad-drawing-library/releases/download/document-workbench-v3.0.3/document-workbench-3.0.3-windows.exe)
- [Windows 安装包（官网备用）](https://download.unknowgiant.cn/document-workbench-3.0.3-windows.exe)
- [PDF 使用说明](使用说明/文档批处理工作台-v3.0.3-使用说明.pdf)
- [Word 使用说明](使用说明/文档批处理工作台-v3.0.3-使用说明.docx)
- [SHA-256 校验文件](使用说明/文档批处理工作台-v3.0.3-SHA256SUMS.txt)
- [软件官网与在线说明](https://unknowgiant.cn/docs/workbench.html)

开发者：刘晓东<br>
单位：河南省信息咨询设计研究有限公司

Windows 可能因安装包尚未使用商业代码签名证书而显示安全提示，请核对 SHA-256 后从上述官方地址安装。

> AI生成
