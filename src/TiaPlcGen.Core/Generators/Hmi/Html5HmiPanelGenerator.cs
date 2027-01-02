using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using TiaPlcGen.Core.Models;
using TiaPlcGen.Core.Services;

namespace TiaPlcGen.Core.Generators.Hmi
{
    /// <summary>
    /// 零依赖单文件交互式 HTML5 人机面板效果图生成器：
    /// 根据所选 4 大主流工业 HMI 风格与目标分辨率，直接生成高保真可点击、可模拟操作、带完整中间变量溯源提示的触屏面板 HTML！
    /// 工程师无需打开威纶通或博途即可在浏览器里直观验收全部页面、翻页 IO 矩阵、气缸/吸嘴/轴手操与 256 位报警联动效果！
    /// </summary>
    public static class Html5HmiPanelGenerator
    {
        public static string GenerateStandaloneHtml5Panel(
            PlcProjectConfig project,
            IDictionary<string, ActuatorTemplate> templates)
        {
            var cfg = project.HmiFramework ?? new HmiFrameworkConfig();
            var map = HmiIntermediateMapService.BuildIntermediateMap(project, templates);
            HmiFrameworkConfig.GetResolutionPixels(cfg.Resolution, out int resW, out int resH);

            string title = string.IsNullOrWhiteSpace(cfg.PanelTitle) ? $"{project.ProjectName} 人机监控系统" : cfg.PanelTitle;
            bool isDark = cfg.TemplateStyle == HmiTemplateStyle.DarkModernScada;
            bool isCompact = cfg.TemplateStyle == HmiTemplateStyle.CompactLeanPanel;
            bool isOee = cfg.TemplateStyle == HmiTemplateStyle.MultiStationLineDashboard;

            string bgMain = isDark ? "#0B1120" : (isOee ? "#EEF2F6" : "#F1F5F9");
            string bgCard = isDark ? "#1E293B" : "#FFFFFF";
            string bgTop = isDark ? "#0F172A" : (isCompact ? "#1D4ED8" : (isOee ? "#0F766E" : "#1E3A8A"));
            string bgNav = isDark ? "#0F172A" : "#1E293B";
            string textMain = isDark ? "#F8FAFC" : "#0F172A";
            string textMuted = isDark ? "#94A3B8" : "#64748B";
            string borderCol = isDark ? "#334155" : "#CBD5E1";

            // 将当前整机数据序列化为纯 JSON 注入 HTML，零外部 CDN 依赖，断网工控现场也能 0.1 秒打开！
            var modelPayload = new
            {
                projectName = project.ProjectName,
                panelTitle = title,
                plcIp = project.PlcIpAddress,
                cpuModel = project.CpuModel,
                styleName = HmiFrameworkConfig.GetStyleDisplayName(cfg.TemplateStyle),
                resolution = $"{resW}x{resH}",
                bridgeDb = map.BridgeDbNumber,
                centralDb = map.CentralDbNumber,
                retainDb = map.RetainDbNumber,
                supportTag = AppBranding.SupportTag,
                stations = project.SubDevices.Select(s => new
                {
                    name = s.Name,
                    prefix = TiaFolderLayout.Prefix(s),
                    ioDb = TiaFolderLayout.IoDbName(s),
                    hmiDb = TiaFolderLayout.HmiDbName(s),
                    actCount = s.Actuators.Count
                }),
                cyls = map.CylSlots.Select(c => new
                {
                    slot = c.SlotCode,
                    station = c.Station.Name,
                    name = c.Actuator.Name,
                    symbol = c.Actuator.SymbolName,
                    s7Base = $"DB{map.BridgeDbNumber}.DBB{c.BaseByteOffset}",
                    plcSrc = c.HmiDbPath
                }),
                nozzles = map.NozzleSlots.Select(n => new
                {
                    slot = n.SlotCode,
                    station = n.Station.Name,
                    name = n.Actuator.Name,
                    symbol = n.Actuator.SymbolName,
                    s7Base = $"DB{map.BridgeDbNumber}.DBB{n.BaseByteOffset}",
                    plcSrc = n.HmiDbPath
                }),
                axes = map.AxisSlots.Select(a => new
                {
                    slot = a.SlotCode,
                    station = a.Station.Name,
                    name = a.Actuator.Name,
                    symbol = a.Actuator.SymbolName,
                    isServo = a.IsServoOrMotion,
                    s7Base = $"DB{map.BridgeDbNumber}.DBB{a.BaseByteOffset}",
                    plcSrc = a.HmiDbPath
                }),
                di = map.DiBindings.Select(d => new { slot = d.SlotCode, s7 = d.S7Address, wt = d.WeintekAddress, src = d.IsolatedDbPath, st = d.Station.Name, cmt = d.Point.Comment }),
                dq = map.DoBindings.Select(d => new { slot = d.SlotCode, s7 = d.S7Address, wt = d.WeintekAddress, src = d.IsolatedDbPath, st = d.Station.Name, cmt = d.Point.Comment }),
                ai = map.AiBindings.Select(d => new { slot = d.SlotCode, s7 = d.S7Address, wt = d.WeintekAddress, src = d.IsolatedDbPath, st = d.Station.Name, cmt = d.Point.Comment }),
                ao = map.AoBindings.Select(d => new { slot = d.SlotCode, s7 = d.S7Address, wt = d.WeintekAddress, src = d.IsolatedDbPath, st = d.Station.Name, cmt = d.Point.Comment }),
                alarms = map.AlarmCatalog.Select(a => new { code = a.AlarmCode, s7 = a.S7AbsoluteBitAddress, st = a.StationName, dev = a.DeviceName, sev = a.Severity, msg = a.Message }),
                intermediateTags = map.AllEntries.Select(e => new { e.SlotCode, e.TagName, e.Group, e.DataType, e.Direction, e.PlcSourcePath, e.S7AbsoluteAddress, e.WeintekAddress, e.BoundScreenName, e.Comment })
            };
            string jsonData = JsonConvert.SerializeObject(modelPayload).Replace("</", "<\\/");

            var sb = new StringBuilder();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"zh-CN\"><head><meta charset=\"UTF-8\">");
            sb.AppendLine($"<title>{Esc(title)} · TIA Studio {AppBranding.Version} HMI 交互框架</title>");
            sb.AppendLine("<style>");
            sb.AppendLine($"*{{box-sizing:border-box;margin:0;padding:0;font-family:'Microsoft YaHei UI',system-ui,sans-serif;}}");
            sb.AppendLine($"body{{background:#0F172A;display:flex;flex-direction:column;align-items:center;padding:16px;min-height:100vh;color:{textMain};}}");
            sb.AppendLine(".meta-bar{width:100%;max-width:1280px;display:flex;justify-content:space-between;color:#94A3B8;font-size:12px;margin-bottom:10px;}");
            sb.AppendLine($".bezel{{width:100%;max-width:{Math.Max(960, Math.Min(resW, 1280))}px;min-height:{Math.Max(560, Math.Min(resH, 760))}px;background:{bgMain};border:6px solid #334155;border-radius:14px;overflow:hidden;display:flex;flex-direction:column;box-shadow:0 24px 60px rgba(0,0,0,.55);}}");
            sb.AppendLine($".topbar{{background:{bgTop};color:#fff;padding:10px 18px;display:flex;align-items:center;justify-content:space-between;}}");
            sb.AppendLine(".badge{display:inline-block;padding:3px 9px;border-radius:999px;font-size:12px;font-weight:600;margin-left:6px;}");
            sb.AppendLine(".b-ok{background:#10B981;color:#fff;} .b-warn{background:#F59E0B;color:#fff;} .b-err{background:#EF4444;color:#fff;} .b-info{background:rgba(255,255,255,.18);color:#fff;}");
            sb.AppendLine(".alarm-ticker{background:#7F1D1D;color:#FEE2E2;padding:5px 16px;font-size:12px;display:flex;justify-content:space-between;align-items:center;}");
            sb.AppendLine(".content{flex:1;padding:14px 16px;overflow:auto;}");
            sb.AppendLine($".card{{background:{bgCard};border:1px solid {borderCol};border-radius:10px;padding:12px 14px;margin-bottom:12px;}}");
            sb.AppendLine(".grid2{display:grid;grid-template-columns:repeat(auto-fill,minmax(290px,1fr));gap:10px;}");
            sb.AppendLine(".grid4{display:grid;grid-template-columns:repeat(auto-fill,minmax(195px,1fr));gap:8px;}");
            sb.AppendLine($".btn{{border:none;border-radius:7px;padding:{(isCompact ? "11px 16px" : "8px 13px")};font-weight:600;font-size:13px;cursor:pointer;transition:.12s;}}");
            sb.AppendLine(".btn-primary{background:#2563EB;color:#fff;} .btn-green{background:#16A34A;color:#fff;} .btn-amber{background:#D97706;color:#fff;} .btn-red{background:#DC2626;color:#fff;} .btn-ghost{background:#E2E8F0;color:#0F172A;}");
            sb.AppendLine(".btn:hover{filter:brightness(1.08);} .btn:active{transform:scale(.97);}");
            sb.AppendLine(".lamp{display:inline-block;width:12px;height:12px;border-radius:50%;background:#94A3B8;margin-right:6px;vertical-align:middle;} .lamp.on{background:#22C55E;box-shadow:0 0 8px #22C55E;} .lamp.err{background:#EF4444;box-shadow:0 0 8px #EF4444;}");
            sb.AppendLine($".nav{{background:{bgNav};display:flex;gap:4px;padding:8px 10px;flex-wrap:wrap;justify-content:center;}}");
            sb.AppendLine(".nav button{background:transparent;color:#CBD5E1;border:1px solid #334155;border-radius:7px;padding:8px 14px;font-size:13px;font-weight:600;cursor:pointer;}");
            sb.AppendLine(".nav button.active{background:#2563EB;color:#fff;border-color:#3B82F6;}");
            sb.AppendLine($"table{{width:100%;border-collapse:collapse;font-size:12px;}} th,td{{border-bottom:1px solid {borderCol};padding:6px 8px;text-align:left;}} th{{color:{textMuted};}}");
            sb.AppendLine(".addr{font-family:Consolas,monospace;color:#0284C7;font-size:11px;}");
            sb.AppendLine("</style></head><body>");
            sb.AppendLine($"<div class=\"meta-bar\"><span>TIA Studio {AppBranding.Version} · 交互式人机面板框架预览（中间变量隔离：DB{map.BridgeDbNumber} / DB{map.CentralDbNumber} / DB{map.RetainDbNumber}，零物理 IO 直连）</span><span>{Esc(AppBranding.SupportTag)}</span></div>");
            sb.AppendLine("<div class=\"bezel\">");
            sb.AppendLine("  <div class=\"topbar\"><div><strong id=\"lblTitle\"></strong><span class=\"badge b-info\" id=\"lblStyle\"></span><span class=\"badge b-ok\" id=\"lblMode\">手动模式</span></div><div><span class=\"badge b-ok\" id=\"lblState\">待机就绪</span><span class=\"badge b-info\" id=\"lblClock\"></span></div></div>");
            sb.AppendLine("  <div class=\"alarm-ticker\"><span id=\"lblTicker\">✔ 当前无活动报警（点击「报警诊断」页可模拟触发任意 256 位精细报警）</span><button class=\"btn btn-ghost\" style=\"padding:3px 10px;font-size:11px;\" onclick=\"resetAlarms()\">一键复位</button></div>");
            sb.AppendLine("  <div class=\"content\" id=\"screenHost\"></div>");
            sb.AppendLine("  <div class=\"nav\" id=\"navHost\"></div>");
            sb.AppendLine("</div>");
            sb.AppendLine($"<script>const DATA = {jsonData};");
            sb.AppendLine("""

const state = { page: 'home', auto: false, running: false, paused: false, homed: false, recipeId: 1, speedPct: 80, total: 1280, ok: 1269, ng: 11, cylState: {}, ioSim: {}, activeAlarms: new Set() };
document.getElementById('lblTitle').textContent = DATA.panelTitle;
document.getElementById('lblStyle').textContent = DATA.styleName + ' · ' + DATA.resolution;
setInterval(()=>{ document.getElementById('lblClock').textContent = new Date().toLocaleTimeString(); }, 1000);
document.getElementById('lblClock').textContent = new Date().toLocaleTimeString();

const PAGES = [
  ['home','运行主页'],['manual','工站手动'],['cyl','气缸与吸嘴(CY/NZ)'],['axis','马达与伺服轴(M)'],
  ['io','IO监控矩阵'],['alarm','256位报警诊断'],['recipe','配方与参数'],['tags','中间变量溯源表']
];
function renderNav(){
  document.getElementById('navHost').innerHTML = PAGES.map(([id,label])=>`<button class="${state.page===id?'active':''}" onclick="switchPage('${id}')">${label}</button>`).join('');
}
function updateHeader(){
  const m = document.getElementById('lblMode'); m.textContent = state.auto ? '自动模式' : '手动模式'; m.className = 'badge ' + (state.auto ? 'b-ok' : 'b-warn');
  const s = document.getElementById('lblState');
  if(state.activeAlarms.size>0){ s.textContent='报警停机('+state.activeAlarms.size+')'; s.className='badge b-err'; }
  else if(state.paused){ s.textContent='暂停保持'; s.className='badge b-warn'; }
  else if(state.running){ s.textContent='自动运行中'; s.className='badge b-ok'; }
  else { s.textContent=state.homed?'已回原就绪':'待机(待回原)'; s.className='badge b-info'; }
  const firstAlm = DATA.alarms.find(a=>state.activeAlarms.has(a.code));
  document.getElementById('lblTicker').textContent = firstAlm ? `⚠ [${firstAlm.code} · ${firstAlm.s7}] ${firstAlm.msg}` : '✔ 当前无活动报警 · 中间变量桥接 DB' + DATA.bridgeDb + ' 通信心跳正常';
}
function cmdMode(a){ state.auto=a; if(!a) state.running=false; updateHeader(); renderPage(); }
function cmdStart(){ if(!state.auto) state.auto=true; if(state.activeAlarms.size===0){ state.running=true; state.paused=false; state.total++; state.ok++; } updateHeader(); renderPage(); }
function cmdStop(){ state.running=false; state.paused=false; updateHeader(); renderPage(); }
function cmdPause(){ state.paused=!state.paused; updateHeader(); renderPage(); }
function cmdHome(){ state.homed=true; updateHeader(); renderPage(); }
function resetAlarms(){ state.activeAlarms.clear(); updateHeader(); renderPage(); }
function toggleCyl(slot, work){ state.cylState[slot]=work; renderPage(); }
function toggleIo(key){ state.ioSim[key]=!state.ioSim[key]; renderPage(); }
function toggleAlarm(code){ if(state.activeAlarms.has(code)) state.activeAlarms.delete(code); else state.activeAlarms.add(code); updateHeader(); renderPage(); }
function switchPage(p){ state.page=p; renderNav(); renderPage(); }

function renderPage(){
  const host = document.getElementById('screenHost');
  if(state.page==='home'){
    host.innerHTML = `<div class="card"><div style="display:flex;gap:8px;flex-wrap:wrap;align-items:center;justify-content:space-between;">
      <div style="display:flex;gap:8px;flex-wrap:wrap;">
        <button class="btn btn-primary" onclick="cmdMode(true)">切换自动</button>
        <button class="btn btn-ghost" onclick="cmdMode(false)">切换手动</button>
        <button class="btn btn-green" onclick="cmdStart()">集中启动</button>
        <button class="btn btn-amber" onclick="cmdPause()">${state.paused?'继续运行':'暂停保持'}</button>
        <button class="btn btn-red" onclick="cmdStop()">集中停止</button>
        <button class="btn btn-primary" onclick="cmdHome()">一键全线回原</button>
      </div>
      <div class="addr">桥接: DB${DATA.bridgeDb}.Sys (0..63) · 零物理 IO 直连</div>
    </div></div>
    <div class="grid4">
      <div class="card"><div style="font-size:12px;opacity:.7;">累计产能 (DB${DATA.bridgeDb}.DBD12)</div><div style="font-size:26px;font-weight:700;margin-top:4px;">${state.total}</div></div>
      <div class="card"><div style="font-size:12px;opacity:.7;">良品 OK / 良率</div><div style="font-size:26px;font-weight:700;color:#16A34A;margin-top:4px;">${state.ok} (${(state.ok*100/Math.max(1,state.total)).toFixed(1)}%)</div></div>
      <div class="card"><div style="font-size:12px;opacity:.7;">当前配方号 / 全局速度</div><div style="font-size:26px;font-weight:700;color:#2563EB;margin-top:4px;">#${state.recipeId} / ${state.speedPct}%</div></div>
      <div class="card"><div style="font-size:12px;opacity:.7;">中间变量总数</div><div style="font-size:26px;font-weight:700;margin-top:4px;">${DATA.intermediateTags.length}</div></div>
    </div>
    <div class="card"><div style="font-weight:700;margin-bottom:8px;">各隔离工位实时总览</div><div class="grid2">${DATA.stations.map(s=>`<div class="card" style="margin:0;"><div style="font-weight:700;">${s.name} (${s.prefix})</div><div style="font-size:12px;opacity:.75;margin:4px 0;">设备数: ${s.actCount} 台 · 回原: ${state.homed?'✔ 已完成':'⏳ 待回原'}</div><div class="addr">隔离块: ${s.ioDb} / ${s.hmiDb} → DB${DATA.bridgeDb}</div></div>`).join('')}</div></div>`;
  } else if(state.page==='manual'){
    host.innerHTML = `<div class="grid2">${DATA.stations.map(s=>`<div class="card"><div style="font-weight:700;margin-bottom:6px;">${s.name} (${s.prefix}) · 工站单动</div><div class="addr" style="margin-bottom:8px;">隔离块: ${s.ioDb} | 控制块: ${s.hmiDb}</div><div style="display:flex;gap:6px;"><button class="btn btn-primary" onclick="cmdHome()">本工位回原</button><button class="btn btn-green" onclick="switchPage('cyl')">气缸调试</button><button class="btn btn-ghost" onclick="switchPage('axis')">伺服调试</button></div></div>`).join('')}</div>`;
  } else if(state.page==='cyl'){
    const list = [...DATA.cyls, ...DATA.nozzles];
    host.innerHTML = `<div class="grid2">${list.length?list.map(c=>{const w=!!state.cylState[c.slot]; return `<div class="card" style="margin:0;"><div style="display:flex;justify-content:space-between;align-items:center;"><strong>${c.slot} · ${c.name}</strong><span class="addr">${c.s7Base}</span></div><div style="font-size:12px;opacity:.75;margin:4px 0;">工位: ${c.station} · 源: ${c.plcSrc}</div><div style="margin:6px 0;"><span class="lamp ${!w?'on':''}"></span>原位 &nbsp;&nbsp; <span class="lamp ${w?'on':''}"></span>动位/吸气</div><div style="display:flex;gap:6px;"><button class="btn btn-primary" onclick="toggleCyl('${c.slot}',true)">动位 / 伸出</button><button class="btn btn-ghost" onclick="toggleCyl('${c.slot}',false)">原位 / 缩回</button></div></div>`;}).join(''):'<div class="card">当前 PLC 尚未添加气缸或吸嘴设备</div>'}</div>`;
  } else if(state.page==='axis'){
    host.innerHTML = `<div class="grid2">${DATA.axes.length?DATA.axes.map(a=>`<div class="card" style="margin:0;"><div style="display:flex;justify-content:space-between;"><strong>${a.slot} · ${a.name}</strong><span class="addr">${a.s7Base}</span></div><div style="font-size:12px;opacity:.75;margin:4px 0;">工位: ${a.station} · 源: ${a.plcSrc}</div><div style="display:flex;gap:6px;flex-wrap:wrap;margin-top:8px;"><button class="btn btn-green">使能 ON</button><button class="btn btn-primary">找原点</button><button class="btn btn-ghost">JOG +</button><button class="btn btn-ghost">JOG -</button><button class="btn btn-red">停止</button></div></div>`).join(''):'<div class="card">当前 PLC 尚未添加电机或伺服轴设备</div>'}</div>`;
  } else if(state.page==='io'){
    const renderBlock = (title, arr) => `<div class="card"><div style="font-weight:700;margin-bottom:8px;">${title}（严格绑定 DB${DATA.bridgeDb}.IoMonitor 中间变量，点击可仿真点亮）</div><div class="grid4">${arr.map(x=>`<div class="card" style="margin:0;padding:8px;cursor:pointer;" onclick="toggleIo('${x.slot}')"><span class="lamp ${state.ioSim[x.slot]?'on':''}"></span><strong>${x.slot}</strong> <span class="addr">${x.s7}</span><div style="font-size:11.5px;margin-top:3px;">${x.cmt}</div><div style="font-size:10.5px;opacity:.65;">← ${x.src}</div></div>`).join('')}</div></div>`;
    host.innerHTML = renderBlock('输入监控 DI ('+DATA.di.length+')', DATA.di) + renderBlock('输出监控 DO ('+DATA.dq.length+')', DATA.dq);
  } else if(state.page==='alarm'){
    host.innerHTML = `<div class="card"><div style="font-weight:700;margin-bottom:8px;">256 位精细离散报警目录（固定 DB${DATA.centralDb}.DBW10..40 · 点击行可模拟触发/消除报警）</div><table><thead><tr><th>状态</th><th>代码</th><th>S7 地址</th><th>工位/设备</th><th>报警内容</th></tr></thead><tbody>${DATA.alarms.map(a=>{const on=state.activeAlarms.has(a.code); return `<tr style="cursor:pointer;${on?'background:rgba(239,68,68,.15);':''}" onclick="toggleAlarm('${a.code}')"><td><span class="lamp ${on?'err':''}"></span>${on?'触发中':'正常'}</td><td>${a.code}</td><td class="addr">${a.s7}</td><td>${a.st}/${a.dev}</td><td>${a.msg}</td></tr>`;}).join('')}</tbody></table></div>`;
  } else if(state.page==='recipe'){
    host.innerHTML = `<div class="card"><div style="font-weight:700;margin-bottom:10px;">断电保持配方参数 (DB_Param_Retain [DB${DATA.retainDb}] ↔ DB${DATA.bridgeDb}.Sys)</div><div style="display:flex;gap:14px;align-items:center;flex-wrap:wrap;"><label>当前配方号 (1~16): <input type="number" min="1" max="16" value="${state.recipeId}" onchange="state.recipeId=this.value;renderPage();" style="width:70px;padding:4px;"></label><label>全局速度倍率 (%): <input type="number" min="10" max="100" value="${state.speedPct}" onchange="state.speedPct=this.value;renderPage();" style="width:70px;padding:4px;"></label></div></div>`;
  } else {
    host.innerHTML = `<div class="card"><div style="font-weight:700;margin-bottom:8px;">全量中间变量与 PLC 隔离源溯源总表（共 ${DATA.intermediateTags.length} 条，零物理 %I/%Q 绑定）</div><table><thead><tr><th>槽位</th><th>中间变量名</th><th>分组</th><th>PLC 隔离源</th><th>S7 中间地址</th><th>威纶通地址</th><th>所属画面</th></tr></thead><tbody>${DATA.intermediateTags.slice(0,120).map(t=>`<tr><td>${t.SlotCode}</td><td>${t.TagName}</td><td>${t.Group}</td><td class="addr">${t.PlcSourcePath}</td><td class="addr">${t.S7AbsoluteAddress}</td><td class="addr">${t.WeintekAddress}</td><td>${t.BoundScreenName}</td></tr>`).join('')}</tbody></table></div>`;
  }
}
renderNav(); updateHeader(); renderPage();
</script></body></html>
""");
            return sb.ToString();
        }

        private static string Esc(string s)
            => (s ?? string.Empty).Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
    }
}
