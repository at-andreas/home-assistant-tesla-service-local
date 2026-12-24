"use strict";
const $=id=>document.getElementById(id);
let authenticated=false;
let busy=false;
let registrationBusy=false;
let pollPlan={enabled:false};
let lastShown="";
let pollFormInitialized=false;
let capsLoaded=false;
let signerReady=false;
let telemetryConfigured=false;
const API_HEADER={"X-Tesla-Service":"1"};
function notice(message,error=false){
  const n=$("notice");n.hidden=false;n.textContent=message;n.className=error?"error":"";
}
async function request(path,method="GET",payload){
  const headers=method==="POST"?{...API_HEADER}:{};
  const options={method,headers,cache:"no-store"};
  if(payload!==undefined){headers["Content-Type"]="application/json";options.body=JSON.stringify(payload);}
  const response=await fetch(path,options);
  let data;
  try{data=await response.json();}catch{throw new Error("Tesla Service nicht erreichbar. (HTTP "+response.status+")");}
  if(!response.ok)throw new Error(data?.error||("HTTP "+response.status));
  return data;
}
function date(value){if(!value)return "–";const d=new Date(value);return Number.isNaN(d.getTime())?"–":d.toLocaleString("de-AT");}
function modeLabel(mode){return ({cache_only:"Nur Cache",live_when_online:"Live/Cache",wake_and_live:"Aufwecken + Live"})[mode]||"Unbekannt";}
function updatePollMode(){
  const wake=$("pollMode").value==="wake_and_live";
  $("pollInterval").min=wake?30:1;
  if(wake && Number($("pollInterval").value)<30)$("pollInterval").value="60";
  $("wakeHint").hidden=!wake;
}
$("pollMode").onchange=updatePollMode;
function syncVehicleButtons(){
  $("pollStop").disabled=busy||!pollPlan.enabled;
  const noVehicle=busy||!authenticated||!$("vehicleSelect").value;
  $("fleetStatus").disabled=noVehicle;
  $("readEndpoint").disabled=noVehicle||!capsLoaded||!$("readSelect").value;
  $("commandSelect").disabled=noVehicle||!capsLoaded;
  $("readSelect").disabled=noVehicle||!capsLoaded;
  $("sendCommand").disabled=noVehicle||!signerReady||!$("commandSelect").value;
  $("configureTelemetry").disabled=noVehicle||!signerReady||!telemetryConfigured;
  $("removeTelemetry").disabled=noVehicle;
  for(const id of ["local","fetch","live","vehicleStatus","wake","pollStart"])$(id).disabled=busy||!authenticated||!$("vehicleSelect").value;
}
async function status(){
  try{
    const s=await request("api/status");
    authenticated=s.authenticated;
    $("serviceVersion").textContent=s.version?"v"+s.version:"–";
    $("statusBadge").textContent=s.authenticated?"Verbunden":s.configured?"Nicht verbunden":"Konfiguration fehlt";
    $("statusBadge").className="pill "+(s.authenticated?"ok":"warn");
    $("domain").textContent=s.appDomain||"Nicht hinterlegt";
    $("callback").textContent=s.redirectUri||"Nicht hinterlegt";
    $("authMessage").textContent=s.message;
    $("expiry").textContent=date(s.expiresAt);
    $("scope").textContent=s.scope;
    $("login").disabled=busy||!s.configured;
    $("register").disabled=registrationBusy||!s.configured;
    $("refresh").disabled=busy||!authenticated;
    $("vehicles").disabled=busy||!authenticated;
    pollPlan=s.poll||{enabled:false};
    $("requestCount").textContent=s.requestsSinceStart??0;
    $("pollBadge").textContent=pollPlan.enabled?"Aktiv":"Inaktiv";
    $("pollBadge").className="pill "+(pollPlan.enabled?"ok":"");
    $("pollInfo").textContent=pollPlan.enabled
      ? pollPlan.vin.slice(-6)+" · "+pollPlan.intervalMinutes+" Min. · "+modeLabel(pollPlan.mode)+" · "+s.pollMessage
      : "Deaktiviert";
    $("pollLast").textContent=date(s.lastPollAt);
    $("pollNext").textContent=date(s.nextPollAt);
    if(!pollFormInitialized){$("pollInterval").value=pollPlan.intervalMinutes||5;$("pollMode").value=pollPlan.mode||"live_when_online";pollFormInitialized=true;updatePollMode();}
    const m=await request("api/mqtt/status");
    $("mqttBadge").textContent=m.connected?"Verbunden":m.enabled?"Nicht verbunden":"Deaktiviert";
    $("mqttBadge").className="pill "+(m.connected?"ok":"warn");
    $("mqttCount").textContent=m.entities;
    $("telemetryLinkState").textContent=m.telemetryConnected?"MQTT verbunden":"Nicht verbunden";
    $("telemetryCount").textContent=m.telemetrySignals;
    $("mqttMessage").textContent=m.message;
    const c=await request("api/capabilities");
    signerReady=c.signerReady;
    telemetryConfigured=c.telemetryConfigured;
    $("signerBadge").textContent=signerReady?"Signaturdienst aktiv":"Nicht bereit";
    $("signerBadge").className="pill "+(signerReady?"ok":"warn");
    if(!capsLoaded){
      for(const cmd of c.commands)$("commandSelect").add(new Option(cmd,cmd));
      for(const read of c.reads)$("readSelect").add(new Option(read,read));
      $("telemetryFields").value=JSON.stringify(c.telemetryFields,null,2);
      if(c.virtualKeyUrl){$("pairKey").href=c.virtualKeyUrl;$("pairKey").hidden=false;}
      capsLoaded=true;
    }
    syncVehicleButtons();
    if(!busy && authenticated && pollPlan.enabled && $("vehicleSelect").value===pollPlan.vin){
      const selected=pollPlan.vin;
      const r=await request("api/vehicles/"+encodeURIComponent(selected)+"/cache");
      if(!busy && $("vehicleSelect").value===selected && r.available && r.snapshot.fetchedAt!==lastShown) render(r);
    }
  }catch(e){notice(e.message,true);}
}
async function work(button,task){
  if(busy)return;
  busy=true;
  const old=button.textContent;
  const selectWasDisabled=$("vehicleSelect").disabled;$("vehicleSelect").disabled=true;
  button.textContent="Bitte warten…";button.disabled=true;
  $("login").disabled=true;$("refresh").disabled=true;$("vehicles").disabled=true;
  syncVehicleButtons();
  try{await task();}catch(e){notice(e.message,true);}
  finally{button.textContent=old;busy=false;if($("vehicleSelect").options.length>1) $("vehicleSelect").disabled=false; else $("vehicleSelect").disabled=selectWasDisabled;await status();}
}
$("register").onclick=async()=>{
  if(registrationBusy||!confirm("Tesla-Partner-App registrieren? Der öffentliche PEM-Schlüssel muss über deine HTTPS-Domain erreichbar sein."))return;
  registrationBusy=true;$("register").disabled=true;
  try{const r=await request("api/register","POST");notice(r.message);}
  catch(e){notice(e.message,true);}
  finally{registrationBusy=false;await status();}
};
$("login").onclick=()=>work($("login"),async()=>{
  const r=await request("api/auth/start","POST");
  const url=new URL(r.url);
  if(url.origin!=="https://auth.tesla.com"||url.pathname!=="/oauth2/v3/authorize")throw new Error("Ungültige Anmelde-URL.");
  $("loginLink").href=url.href;$("loginLink").hidden=false;
  notice("Anmeldung vorbereitet. Öffne „Bei Tesla anmelden“ innerhalb von 10 Minuten.");
});
$("refresh").onclick=()=>work($("refresh"),async()=>{await request("api/auth/refresh","POST");notice("Token erneuert.");});
$("vehicles").onclick=()=>work($("vehicles"),async()=>{
  const r=await request("api/vehicles","POST");
  const select=$("vehicleSelect");select.replaceChildren();
  select.add(new Option("Fahrzeug auswählen",""));
  for(const v of r){const o=new Option((v.name||"Tesla")+" · "+v.state+" · "+v.vin.slice(-6),v.vin);o.dataset.state=v.state;select.add(o);}
  if(r.length===1)select.value=r[0].vin;
  else if(pollPlan.enabled && r.some(v=>v.vin===pollPlan.vin))select.value=pollPlan.vin;
  displayState(select.selectedOptions[0]?.dataset.state);lastShown="";
  select.disabled=false;
  $("snapshot").hidden=true;
  notice(r.length+" Fahrzeug(e) gefunden.");
});
function displayState(state){
  $("vehicleState").textContent=({online:"Online",offline:"Offline",asleep:"Schlafend",unknown:"Unbekannt"})[state]||state||"–";
  $("vehicleState").style.color=state==="online"?"var(--green)":"var(--muted)";
}
$("vehicleSelect").onchange=()=>{$("snapshot").hidden=true;lastShown="";displayState($("vehicleSelect").selectedOptions[0]?.dataset.state);syncVehicleButtons();};
function format(v,suffix=""){return v===null||v===undefined?"–":typeof v==="number"?v.toLocaleString("de-AT")+suffix:String(v)+suffix;}
function render(r){
  if(!r.available){$("snapshot").hidden=true;notice("Noch keine lokalen Fahrzeugdaten vorhanden.");return;}
  const s=r.snapshot,d=s.data||{},charge=d.charge_state||{},climate=d.climate_state||{},vehicle=d.vehicle_state||{};
  lastShown=s.fetchedAt;
  $("snapshot").hidden=false;
  $("fetched").textContent=(s.source==="live"?"Live-Abruf: ":"Cache-Abruf: ")+date(s.fetchedAt);
  const items=[
    ["Akkustand",format(charge.battery_level," %")],
    ["Ladestatus",format(charge.charging_state)],
    ["Ladeleistung",format(charge.charger_power," kW")],
    ["Innen",format(climate.inside_temp," °C")],
    ["Außen",format(climate.outside_temp," °C")],
    ["Verriegelung",vehicle.locked===true?"Verriegelt":vehicle.locked===false?"Entriegelt":"–"]
  ];
  const all=$("metrics");all.replaceChildren();
  for(const [label,value] of items){
    const card=document.createElement("div");card.className="metric";
    const small=document.createElement("small");small.textContent=label;
    const strong=document.createElement("strong");strong.textContent=value;
    card.append(small,strong);all.append(card);
  }
  $("raw").textContent=JSON.stringify(d,null,2);
}
function getVin(){return encodeURIComponent($("vehicleSelect").value);}
$("local").onclick=()=>work($("local"),async()=>render(await request("api/vehicles/"+getVin()+"/cache")));
$("fetch").onclick=()=>work($("fetch"),async()=>{render(await request("api/vehicles/"+getVin()+"/fetch","POST"));notice("Tesla-Cache abgerufen.");});
$("live").onclick=()=>{if(confirm("Live-Abfrage durchführen? Diese und die vorherige Online-Statusabfrage können kostenpflichtig sein. Das Auto wird nicht aufgeweckt."))work($("live"),async()=>{render(await request("api/vehicles/"+getVin()+"/live","POST"));notice("Live-Daten abgerufen.");});};
$("vehicleStatus").onclick=()=>work($("vehicleStatus"),async()=>{
  const r=await request("api/vehicles/"+getVin()+"/status","POST");
  displayState(r.state);notice("Fahrzeugstatus aktualisiert.");
});
$("wake").onclick=()=>{
  if(!confirm("Tesla aufwecken und anschließend Live-Daten abrufen? Aufwecken und API-Abfragen können Kosten verursachen."))return;
  work($("wake"),async()=>{
    const base="api/vehicles/"+getVin();
    let r=await request(base+"/wake","POST");
    displayState(r.state);notice(r.message);
    for(let i=0;r.state!=="online"&&i<6;i++){
      await new Promise(resolve=>setTimeout(resolve,10000));
      r=await request(base+"/status","POST");displayState(r.state);
    }
    if(r.state==="online"){render(await request(base+"/live","POST"));notice("Fahrzeug online. Live-Daten abgerufen.");}
    else notice("Fahrzeug noch nicht online. Bitte später den Status prüfen. Kein erneutes automatisches Aufwecken.");
  });
};
$("pollStart").onclick=()=>{
  const minutes=Number($("pollInterval").value);
  const mode=$("pollMode").value;
  const min=mode==="wake_and_live"?30:1;
  if(!Number.isInteger(minutes)||minutes<min||minutes>60){notice("Bitte ein Intervall von "+min+" bis 60 Minuten angeben.",true);return;}
  const extra=mode==="wake_and_live"?" Das Fahrzeug wird bei Bedarf aktiv aufgeweckt. Das kann den Standby-Verbrauch erhöhen.":"";
  if(!confirm("Automatische Fahrzeugabfragen alle "+minutes+" Minuten aktivieren? Sie laufen auch nach Schließen der Oberfläche und nach einem Neustart weiter und können kostenpflichtig sein."+extra))return;
  work($("pollStart"),async()=>{
    await request("api/poll","POST",{enabled:true,vin:$("vehicleSelect").value,intervalMinutes:minutes,mode});
    notice("Automatische Abfragen aktiviert.");
  });
};
$("pollStop").onclick=()=>work($("pollStop"),async()=>{
  await request("api/poll","POST",{enabled:false,vin:"",intervalMinutes:5,mode:"live_when_online"});
  notice("Automatische Abfragen deaktiviert. Ein bereits laufender Abruf kann noch abgeschlossen werden.");
});
const commandExamples={
  actuate_trunk:{which_trunk:"rear"},set_charge_limit:{percent:80},set_charging_amps:{charging_amps:16},
  set_temps:{driver_temp:22,passenger_temp:22},remote_seat_heater_request:{seat_position:0,level:2},
  set_sentry_mode:{on:true},set_vehicle_name:{vehicle_name:"Model Y"},adjust_volume:{volume:3},
  schedule_software_update:{offset_sec:0},set_scheduled_charging:{enable:true,time:420}
};
function showOperation(data){$("operationResult").textContent=JSON.stringify(data,null,2);$("operationResult").hidden=false;}
function baseVehicle(){return "api/vehicles/"+getVin();}
$("commandSelect").onchange=()=>{
  $("commandParams").value=JSON.stringify(commandExamples[$("commandSelect").value]||{},null,2);syncVehicleButtons();
};
$("readSelect").onchange=syncVehicleButtons;
$("fleetStatus").onclick=()=>work($("fleetStatus"),async()=>showOperation(await request(baseVehicle()+"/fleet-status","POST")));
$("readEndpoint").onclick=()=>work($("readEndpoint"),async()=>showOperation(await request(baseVehicle()+"/detail/"+encodeURIComponent($("readSelect").value))));
$("sendCommand").onclick=()=>{
  const cmd=$("commandSelect").value;
  let parameters;
  try{parameters=JSON.parse($("commandParams").value);if(!parameters||Array.isArray(parameters)||typeof parameters!=="object")throw new Error();}
  catch{notice("Bitte ein gültiges JSON-Objekt eingeben.",true);return;}
  if(!confirm("Tesla-Befehl "+cmd+" wirklich senden? Das Fahrzeug kann seinen Zustand ändern."))return;
  if(/erase|pin|remote_start|homelink|unlock|trunk|window|software_update|parental|speed_limit/.test(cmd)&&!confirm("Sicherheitsrelevanten Fahrzeugbefehl ausdrücklich bestätigen?"))return;
  work($("sendCommand"),async()=>{showOperation(await request(baseVehicle()+"/commands/"+encodeURIComponent(cmd),"POST",{parameters,confirmed:true}));notice("Tesla-Befehl übermittelt. Fahrzeugstatus prüfen.");});
};
$("configureTelemetry").onclick=()=>{
  let fields;
  try{fields=JSON.parse($("telemetryFields").value);if(!fields||Array.isArray(fields)||typeof fields!=="object")throw new Error();}
  catch{notice("Bitte gültige Signal-Intervalle als JSON eingeben.",true);return;}
  if(!confirm("Fleet Telemetry für das gewählte Fahrzeug konfigurieren? Signale können Kosten verursachen."))return;
  work($("configureTelemetry"),async()=>{showOperation(await request(baseVehicle()+"/telemetry/configure","POST",{fields,confirmed:true}));notice("Streaming-Konfiguration gesendet. Synchronisierung prüfen.");});
};
$("removeTelemetry").onclick=()=>{
  if(confirm("Die Fleet-Telemetry-Konfiguration dieser Anwendung vom Fahrzeug entfernen?"))
    work($("removeTelemetry"),async()=>showOperation(await request(baseVehicle()+"/telemetry/delete","POST",{confirmed:true})));
};
status();setInterval(()=>{if(!busy&&!registrationBusy)status();},5000);
