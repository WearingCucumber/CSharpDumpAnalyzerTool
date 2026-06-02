# ProcDumpGui

这是一个 .NET Framework 4.7.2 WPF 小工具，用来通过图形界面调用 Sysinternals ProcDump，并分析 .NET Full Dump 的托管堆类型占用排行。

## 功能

- 刷新并过滤本机进程
- 默认读取程序运行目录下的 `Procdump` 文件夹
- 选择 `procdump64.exe` 或 `procdump.exe`
- 选择 dump 输出目录
- 立即生成 Full Dump：`-ma`
- 内存超过阈值时自动抓取：`-ma -m -n -s`
- 显示 ProcDump 命令预览和执行日志
- 运行中可取消
- 选择 `.dmp` 文件并分析 .NET 托管堆类型占用排行

## 默认 ProcDump 路径

程序启动时会自动查找：

```text
程序运行目录\Procdump\procdump64.exe
```

如果是 32 位系统，会优先查找：

```text
程序运行目录\Procdump\procdump.exe
```

例如 Release 运行目录可以这样放：

```text
bin\Release\
  ProcDumpGui.exe
  Procdump\
    procdump64.exe
```

找不到默认文件时，界面仍然允许手动浏览选择。

## 使用

1. 用 Visual Studio 2019/2022 打开 `ProcDumpGui.sln`
2. 编译并运行
3. 把 `procdump64.exe` 放到程序运行目录的 `Procdump` 文件夹，或在界面中手动选择
4. 选择目标进程
5. 选择抓取模式并点击“开始抓取”

ProcDump 下载地址：https://learn.microsoft.com/sysinternals/downloads/procdump

## 分析 Dump

1. 打开“分析 Dump”页签
2. 选择一个 Full Dump `.dmp` 文件
3. 点击“开始分析”
4. 查看类型排行

结果里重点看：

- `总大小(MB)` 越大，越值得优先排查
- `对象数量` 持续上涨，通常代表集合、缓存、事件引用或 ViewModel 泄漏
- `System.Byte[]`、`System.String`、`BitmapImage`、`BitmapSource`、业务实体类、ViewModel 类是 WPF 项目的重点关注对象

如果提示没有找到 CLR，通常说明这个 dump 不是 .NET 进程，或者不是完整 dump。

如果分析失败，仍建议用 WinDbg + SOS 做深度分析，例如：

```text
!dumpheap -stat
!gcroot 对象地址
```

## 常用参数说明

- `-accepteula`：自动接受 Sysinternals EULA
- `-ma`：生成完整内存 dump
- `-m 2048`：进程提交内存超过 2048 MB 时触发
- `-n 3`：最多抓取 3 次
- `-s 10`：触发间隔至少 10 秒
