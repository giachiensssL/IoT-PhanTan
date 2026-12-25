const $ = (s) => document.querySelector(s);
const $$ = (s) => document.querySelectorAll(s);

document.getElementById("sidebarToggle")?.addEventListener("click", () => {
  document.getElementById("sidebar").classList.toggle("open");
});

document.querySelectorAll(".iot-sidebar a.nav-link").forEach(a => {
  if (location.pathname.toLowerCase() === new URL(a.href).pathname.toLowerCase()) a.classList.add("active");
});

let signalRConnection = null;
const seenEventKeys = new Set();
function trackEvent(key) {
  if (!key) return true;
  if (seenEventKeys.has(key)) return false;
  seenEventKeys.add(key);
  if (seenEventKeys.size > 500) {
    const first = seenEventKeys.values().next().value;
    seenEventKeys.delete(first);
  }
  return true;
}

function setConnectionIndicator(state, text) {
  const el = $("#signalrStatus");
  if (!el) return;
  el.classList.remove("is-online", "is-reconnecting", "is-offline");
  el.classList.add(state);
  el.innerHTML = `<i></i> ${text}`;
}

async function startRealtime() {
  if (!window.signalR) return;
  signalRConnection = new signalR.HubConnectionBuilder()
    .withUrl("/sensorHub")
    .withAutomaticReconnect([0, 2000, 5000, 10000])
    .build();

  signalRConnection.onreconnecting(() => setConnectionIndicator("is-reconnecting", "Đang kết nối lại..."));
  signalRConnection.onreconnected(() => setConnectionIndicator("is-online", "Kết nối trực tiếp"));
  signalRConnection.onclose(() => setConnectionIndicator("is-offline", "Mất kết nối SignalR"));

  signalRConnection.on("ReceiveSensorData", payload => {
    updateDashboardCharts(payload);
  });
  signalRConnection.on("ReceiveMeasurement", payload => {
    if (!trackEvent(`m:${payload.sensorCode}:${payload.measuredAt}`)) return;
    const deviceKey = payload.deviceCode || payload.sensorCode;
    updateDashboardCharts({
      deviceId: deviceKey,
      recordedAt: payload.measuredAt,
      temperature: payload.sensorType === "Temperature" ? payload.value : undefined,
      humidity: payload.sensorType === "Humidity" ? payload.value : undefined,
      co2: payload.sensorType === "CO2" ? payload.value : undefined
    });
    const row = document.querySelector(`#liveSensorsTable tr[data-sensor-code="${payload.sensorCode}"]`);
    if (row) {
      row.querySelector(".sensor-value").textContent = `${Number(payload.value).toFixed(1)} ${payload.unit || ""}`;
      const badge = row.querySelector(".sensor-status");
      if (badge) {
        badge.textContent = payload.alertStatus !== "Normal" ? payload.alertStatus : "Online";
        badge.className = "badge-status sensor-status " + (payload.alertStatus === "Critical" ? "badge-abnormal" : (payload.alertStatus === "Warning" ? "badge-offline" : "badge-online"));
      }
    }
  });
  signalRConnection.on("ReceiveAlert", payload => {
    if (!trackEvent(`a:${payload.id}:${payload.severity}`)) return;
    showToast("Cảnh báo mới", payload.message);
    const alertCount = $("#overviewAlertCount");
    if (alertCount) alertCount.textContent = (parseInt(alertCount.textContent || "0", 10) + 1);
    const recent = $("#recentAlertsBody");
    if (recent) {
      const tr = document.createElement("tr");
      tr.innerHTML = `<td>${payload.sensorCode || payload.deviceId || ""}</td><td>${payload.message}<div class="text-secondary">${new Date(payload.triggeredAt).toLocaleString("vi-VN")}</div></td><td><span class="badge-status ${payload.severity === "Critical" ? "badge-abnormal" : "badge-offline"}">${payload.severity}</span></td>`;
      recent.prepend(tr);
      while (recent.children.length > 5) recent.lastElementChild.remove();
    }
  });
  signalRConnection.on("DeviceStatusChanged", payload => {
    if (payload.status === "Offline") showToast("Thiết bị Offline", payload.deviceId);
  });
  try {
    await signalRConnection.start();
    setConnectionIndicator("is-online", "Kết nối trực tiếp");
  } catch (e) {
    setConnectionIndicator("is-offline", "SignalR chưa sẵn sàng");
    console.warn("SignalR unavailable", e);
  }
}

function showToast(title, message) {
  let box = $("#toastBox");
  if (!box) {
    box = document.createElement("div");
    box.id = "toastBox";
    box.className = "toast-box";
    document.body.appendChild(box);
  }
  const alert = document.createElement("div");
  alert.className = "toast show align-items-center text-bg-danger border-0 mb-2";
  alert.innerHTML = `<div class="d-flex"><div class="toast-body"><strong>${title}</strong><div>${message}</div></div><button type="button" class="btn-close btn-close-white me-2 m-auto"></button></div>`;
  box.appendChild(alert);
  alert.querySelector("button").onclick = () => alert.remove();
  setTimeout(() => alert.remove(), 7000);
}

function makeChart(canvasId, label, color) {
  const canvas = document.getElementById(canvasId);
  if (!canvas) return null;
  return new Chart(canvas, {
    type: "line",
    data: { labels: [], datasets: [] },
    options: {
      responsive: true, maintainAspectRatio: false, animation: false,
      interaction: { intersect: false, mode: "index" },
      plugins: { legend: { position: "bottom" } },
      scales: { x: { ticks: { maxTicksLimit: 8 } }, y: { beginAtZero: false } }
    }
  });
}

const colors = ["#2563EB", "#16A34A", "#F59E0B"];
function chartDataset(chart, deviceId, label, color, valueField) {
  let ds = chart.data.datasets.find(x => x.label === deviceId);
  if (!ds) {
    ds = { label: deviceId, borderColor: color, backgroundColor: color, borderWidth: 2, pointRadius: 2, tension: .25, data: [] };
    chart.data.datasets.push(ds);
  }
  return ds;
}

function updateDashboardCharts(payload) {
  ["tempChart", "humidityChart"].forEach(id => {
    const chart = window[id];
    if (!chart) return;
  });
  const temp = window.tempChart, humidity = window.humidityChart;
  if (temp && payload.temperature !== undefined && payload.temperature !== null) {
    const time = new Date(payload.recordedAt).toLocaleTimeString("vi-VN", {hour:"2-digit",minute:"2-digit",second:"2-digit"});
    if (!temp.data.labels.includes(time)) temp.data.labels.push(time);
    chartDataset(temp, payload.deviceId, payload.deviceId, colors[chartDeviceIndex(payload.deviceId)], "temperature").data.push(payload.temperature);
    temp.data.labels = temp.data.labels.slice(-30);
    temp.data.datasets.forEach(d => d.data = d.data.slice(-30));
    temp.update("none");
  }
  if (humidity && payload.humidity !== undefined && payload.humidity !== null) {
    const time = new Date(payload.recordedAt).toLocaleTimeString("vi-VN", {hour:"2-digit",minute:"2-digit",second:"2-digit"});
    if (!humidity.data.labels.includes(time)) humidity.data.labels.push(time);
    chartDataset(humidity, payload.deviceId, payload.deviceId, colors[chartDeviceIndex(payload.deviceId)], "humidity").data.push(payload.humidity);
    humidity.data.labels = humidity.data.labels.slice(-30);
    humidity.data.datasets.forEach(d => d.data = d.data.slice(-30));
    humidity.update("none");
  }
  const liveTemp = window.liveTempChart, liveHumidity = window.liveHumidityChart;
  if (liveTemp) {
    const selected = $("#monitorDevice")?.value;
    if (selected && selected !== payload.deviceId) return;
    const time = new Date(payload.recordedAt).toLocaleTimeString("vi-VN", {hour:"2-digit",minute:"2-digit",second:"2-digit"});
    if (!liveTemp.data.labels.includes(time)) liveTemp.data.labels.push(time);
    if (payload.temperature !== undefined && payload.temperature !== null)
      chartDataset(liveTemp, payload.deviceId, payload.deviceId, colors[chartDeviceIndex(payload.deviceId)], "temperature").data.push(payload.temperature);
    if (payload.humidity !== undefined && payload.humidity !== null)
      chartDataset(liveHumidity, payload.deviceId, payload.deviceId, colors[chartDeviceIndex(payload.deviceId)], "humidity").data.push(payload.humidity);
    liveTemp.data.labels = liveTemp.data.labels.slice(-60);
    liveHumidity.data.labels = liveTemp.data.labels;
    liveTemp.data.datasets.forEach(d => d.data=d.data.slice(-60));
    liveHumidity.data.datasets.forEach(d => d.data=d.data.slice(-60));
    liveTemp.update("none"); liveHumidity.update("none");
  }
}

function chartDeviceIndex(id) {
  return parseInt((id || "").replace(/\D/g,""),10) % colors.length || 0;
}

async function loadInitialCharts() {
  if (!window.Chart) return;
  if ($("#tempChart")) window.tempChart = makeChart("tempChart", "Nhiệt độ", "#2563EB");
  if ($("#humidityChart")) window.humidityChart = makeChart("humidityChart", "Độ ẩm", "#2563EB");
  if ($("#liveTempChart")) {
    window.liveTempChart = makeChart("liveTempChart", "Nhiệt độ", "#2563EB");
    window.liveHumidityChart = makeChart("liveHumidityChart", "Độ ẩm", "#2563EB");
  }
  if (window.initialReadings) {
    window.initialReadings.forEach(r => updateDashboardCharts({
      ...r,
      recordedAt: r.recordedAt,
      temperature: r.temperature,
      humidity: r.humidity
    }));
  }
}

async function loadDevicesFilter() {
  try {
    const res = await fetch("/sensors");
    if (!res.ok) return;
    const sensors = await res.json();
    window.registeredSensors = sensors;
    const select = $("#historyDevice");
    if (select) sensors.forEach(s => select.add(new Option(`${s.sensorCode} - ${s.name}`, s.sensorCode)));
  } catch {}
}

let historyPage = 1;
function changeHistoryPage(delta) {
  historyPage = Math.max(1, historyPage + delta);
  loadHistory();
}

async function loadHistory() {
  const sensorCode = $("#historyDevice")?.value || "";
  const from = $("#historyFrom")?.value;
  const to = $("#historyTo")?.value;
  const params = new URLSearchParams({ page: String(historyPage), pageSize: "50" });
  if (sensorCode) params.set("sensorCode", sensorCode);
  if (from) params.set("from", new Date(from).toISOString());
  if (to) params.set("to", new Date(to).toISOString());

  let items = [];
  let total = 0;
  const res = await fetch(`/sensors/readings?${params}`);
  if (res.ok) {
    const data = await res.json();
    items = data.items || [];
    total = data.total || 0;
  }

  const pageInfo = $("#historyPageInfo");
  if (pageInfo) pageInfo.textContent = `Trang ${historyPage} (${total} bản ghi)`;

  const body = $("#historyBody");
  if (!body) return;
  body.innerHTML = items.map((r, i) => `<tr><td>${(historyPage - 1) * 50 + i + 1}</td><td><strong>${r.sensorCode}</strong><div class="text-secondary">${r.sensorName}</div></td><td>${r.value} ${r.unit || ""}</td><td>${r.minThreshold ?? "-"} ~ ${r.maxThreshold ?? "-"} ${r.unit || ""}</td><td>${new Date(r.measuredAt).toLocaleString("vi-VN")}</td><td><span class="badge-status ${r.isAlert ? "badge-abnormal" : "badge-online"}">${r.alertStatus}</span></td></tr>`).join("");
  window.historyCsv = items;
}

async function registerSensor() {
  const payload = {
    sensorCode: $("#regSensorCode").value,
    name: $("#regSensorName").value,
    sensorType: $("#regSensorType").value,
    unit: $("#regSensorUnit").value,
    location: $("#regSensorLocation").value,
    minThreshold: parseFloat($("#regMinThreshold").value),
    maxThreshold: parseFloat($("#regMaxThreshold").value)
  };
  const res = await fetch("/sensors", { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(payload) });
  if (res.ok) location.reload();
  else alert(await res.text());
}

async function loadAlerts() {
  const res = await fetch("/api/alerts?pageSize=200");
  if (!res.ok) return;
  const data = await res.json();
  const items = data.items;
  $("#alertTotal").textContent = data.total;
  $("#alertOpen").textContent = items.filter(x=>x.status==="Open").length;
  $("#alertResolved").textContent = items.filter(x=>x.status==="Resolved").length;
  $("#alertCritical").textContent = items.filter(x=>x.severity==="Critical").length;
  renderAlerts(items);
}
function renderAlerts(items) {
  const search = ($("#alertSearch")?.value || "").toLowerCase();
  const status = $("#alertStatusFilter")?.value || "";
  const severity = $("#alertSeverityFilter")?.value || "";
  const body = $("#alertsBody");
  if (!body) return;
  body.innerHTML = items
    .filter(x => (!status || x.status === status) && (!severity || x.severity === severity) && (!search || JSON.stringify(x).toLowerCase().includes(search)))
    .map(a => `<tr><td>AL-${String(a.id).padStart(4,"0")}</td><td>${a.sensor?.sensorCode||a.device?.deviceCode||""}</td><td>${a.alertType}</td><td>${a.actualValue} / ${a.thresholdValue}</td><td>${new Date(a.triggeredAt).toLocaleString("vi-VN")}</td><td><span class="badge-status ${a.severity==="Critical"?"badge-abnormal":"badge-offline"}">${a.severity}</span></td><td>${a.status}</td><td class="d-flex gap-1">${a.status==="Open"?`<button class="btn btn-sm btn-outline-primary" onclick="acknowledgeAlert(${a.id})">Xác nhận</button>`:""}${a.status!=="Resolved"?`<button class="btn btn-sm btn-outline-secondary" onclick="resolveAlert(${a.id})">Xử lý</button>`:"<i class='bi bi-check2-circle text-success'></i>"}</td></tr>`).join("");
}
async function acknowledgeAlert(id) {
  const res = await fetch(`/api/alerts/${id}/acknowledge`, { method:"PUT" });
  if (res.ok) loadAlerts();
  else alert("Chỉ tài khoản Admin mới được xác nhận cảnh báo.");
}
async function resolveAlert(id) {
  const note = prompt("Ghi chú xử lý:");
  if (note === null) return;
  const res = await fetch(`/api/alerts/${id}/resolve`, { method:"PUT", headers:{"Content-Type":"application/json"}, body:JSON.stringify(note) });
  if (res.ok) loadAlerts();
  else alert("Chỉ tài khoản Admin mới được xử lý cảnh báo.");
}

async function saveDevice() {
  const id = $("#deviceId").value;
  const payload = { deviceCode:$("#deviceCode").value, name:$("#deviceName").value, location:$("#deviceLocation").value, description:$("#deviceDescription").value, deviceType:$("#deviceType").value, isEnabled:$("#deviceEnabled").checked };
  const res = await fetch(id?`/api/devices/${id}`:"/api/devices", { method:id?"PUT":"POST", headers:{"Content-Type":"application/json"}, body:JSON.stringify(payload) });
  if (res.ok) location.reload(); else alert(await res.text());
}
function editDevice(id,code,name,location,description,type,enabled) {
  $("#deviceId").value=id; $("#deviceCode").value=code; $("#deviceName").value=name; $("#deviceLocation").value=location; $("#deviceDescription").value=description; $("#deviceType").value=type; $("#deviceEnabled").checked=enabled;
  bootstrap.Modal.getOrCreateInstance($("#deviceModal")).show();
}

async function saveConfiguration() {
  const id = $("#configId").value;
  const payload={temperatureMin:$("#tempMin").value,temperatureMax:$("#tempMax").value,humidityMin:$("#humidityMin").value,humidityMax:$("#humidityMax").value,isActive:true};
  const res=await fetch(`/api/configurations/${id}`,{method:"PUT",headers:{"Content-Type":"application/json"},body:JSON.stringify(payload)});
  if(res.ok)showToast("Đã lưu","Cấu hình ngưỡng đã được cập nhật");
  else alert(await res.text());
}
function resetConfiguration(){ $("#tempMin").value=18;$("#tempMax").value=35;$("#humidityMin").value=30;$("#humidityMax").value=70; }

function initDevicePage() {
  $("#deviceSearch")?.addEventListener("input", filterDevices);
  $("#statusFilter")?.addEventListener("change", filterDevices);
}
function filterDevices(){
  const text=($("#deviceSearch")?.value||"").toLowerCase(), status=$("#statusFilter")?.value||"";
  $$("#devicesTable tbody tr").forEach(tr=>{
    tr.style.display=(tr.textContent.toLowerCase().includes(text)&&(!status||tr.dataset.status===status))?"":"none";
  });
}

document.addEventListener("DOMContentLoaded", () => {
  startRealtime();
  loadInitialCharts();
  loadDevicesFilter();
  initDevicePage();
  $("#loadHistory")?.addEventListener("click", loadHistory);
  $("#historyDevice")?.addEventListener("change", loadHistory);
  if ($("#historyBody")) loadHistory();
  if ($("#alertsBody")) loadAlerts();
  $("#alertSearch")?.addEventListener("input", () => { const res={items:window.alertItems};});
  $("#alertStatusFilter")?.addEventListener("change", () => loadAlerts());
  $("#exportCsv")?.addEventListener("click", () => {
    const rows=[["STT","Thiet bi","Nhiet do","Do am","Thoi gian","Trang thai"],...(window.historyCsv||[]).map((r,i)=>[i+1,r.device?.deviceCode,r.temperature,r.humidity,r.recordedAt,r.status])];
    const csv=rows.map(r=>r.map(v=>`"${String(v??"").replaceAll('"','""')}"`).join(",")).join("\n");
    const link=document.createElement("a");link.href=URL.createObjectURL(new Blob(["\ufeff"+csv],{type:"text/csv;charset=utf-8"}));link.download="sensor-history.csv";link.click();
  });
  $("#pauseMonitor")?.addEventListener("click", e=>{
    if (!window.paused) window.paused=true; else window.paused=false;
    e.currentTarget.innerHTML=window.paused?'Tiếp tục':'Tạm dừng';
  });
});
