"use strict";
const UI_VERSION="0.3.11";
const t=(key,...args)=>(globalThis.TeslaResources?.[key]??key).replace(/\{(\d+)\}/g,(match,index)=>args[index]??match);
const $=id=>document.getElementById(id);
let authenticated=false;
let locationEnabled=null;
let busy=false;
let registrationBusy=false;
let pollPlan={enabled:false};
let lastShown="";
let pollFormInitialized=false;
let capsLoaded=false;
let signerReady=false;
let telemetryConfigured=false;
let confirmActions=true,confirmSensitiveActions=true,telemetryProfiles={};
const confirmAction=message=>!confirmActions||confirm(message);
const confirmSensitive=message=>!confirmSensitiveActions||confirm(message);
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
  try{data=await response.json();}catch{throw new Error(t("ui_unreachable",response.status));}
  if(!response.ok)throw new Error(data?.error||("HTTP "+response.status));
  return data;
}
function date(value){if(!value)return "–";const d=new Date(value);return Number.isNaN(d.getTime())?"–":d.toLocaleString(t("locale"));}
function modeLabel(mode){return ({cache_only:t("mode_cache"),live_when_online:t("mode_live"),wake_and_live:t("mode_wake")})[mode]||t("unknown");}
function updatePollMode(){
  const wake=$("pollMode").value==="wake_and_live";
  $("pollInterval").min=wake?30:1;
  if(wake && Number($("pollInterval").value)<30)$("pollInterval").value="60";
  $("wakeHint").hidden=!wake;
}
$("pollMode").onchange=updatePollMode;
function syncVehicleButtons(){
  $("pollStop").disabled=busy||!pollPlan.enabled;
  $("liveBlock").disabled=busy||!authenticated||!$("vehicleSelect").value;
  for(const opt of $("liveBlock").options) {
    if(opt.value==="default"||opt.value==="location_data")opt.disabled=locationEnabled===false;
  }
  if($("liveBlock").selectedOptions[0]?.disabled)$("liveBlock").value="combined";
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
    if(s.version!==UI_VERSION) throw new Error(t("ui_version_mismatch"));
    authenticated=s.authenticated;
    locationEnabled=s.locationEnabled===true;
    $("serviceVersion").textContent=s.version?"v"+s.version:"–";
    $("statusBadge").textContent=s.authenticated?t("connected"):s.configured?t("not_connected"):t("configuration_missing");
    $("statusBadge").className="pill "+(s.authenticated?"ok":"warn");
    $("domain").textContent=s.appDomain||t("not_configured");
    $("callback").textContent=s.redirectUri||t("not_configured");
    $("authMessage").textContent=s.message;
    $("expiry").textContent=date(s.expiresAt);
    $("scope").textContent=s.scope;
    $("login").disabled=busy||!s.configured;
    $("register").disabled=registrationBusy||!s.configured;
    $("refresh").disabled=busy||!authenticated;
    $("vehicles").disabled=busy||!authenticated;
    pollPlan=s.poll||{enabled:false};
    $("requestCount").textContent=s.requestsSinceStart??0;
    $("pollBadge").textContent=pollPlan.enabled?t("active"):t("inactive");
    $("pollBadge").className="pill "+(pollPlan.enabled?"ok":"");
    $("pollInfo").textContent=pollPlan.enabled
      ? pollPlan.vin.slice(-6)+" · "+pollPlan.intervalMinutes+" "+t("minutes_short")+" · "+modeLabel(pollPlan.mode)+" · "+s.pollMessage
      : t("disabled");
    $("pollLast").textContent=date(s.lastPollAt);
    $("pollNext").textContent=date(s.nextPollAt);
    if(!pollFormInitialized){$("pollInterval").value=pollPlan.intervalMinutes||5;$("pollMode").value=pollPlan.mode||"live_when_online";pollFormInitialized=true;updatePollMode();}
    const m=await request("api/mqtt/status");
    $("mqttBadge").textContent=m.connected?t("connected"):m.enabled?t("not_connected"):t("disabled");
    $("mqttBadge").className="pill "+(m.connected?"ok":"warn");
    $("mqttCount").textContent=m.entities;
    $("telemetryLinkState").textContent=m.telemetryConnected?t("mqtt_connected"):t("not_connected");
    $("telemetrySource").textContent=({local:t("telemetry_local"),remote:t("telemetry_remote"),disabled:t("disabled")})[m.telemetrySource]||t("unknown");
    $("telemetryVehicleState").textContent=({online:t("connected"),offline:t("not_connected")})[m.telemetryVehicleState]||t("unknown");
    $("telemetryLastSignal").textContent=date(m.telemetryLastSignalAt);
    $("telemetryPackets").textContent=m.telemetryPackets;
    $("telemetryCount").textContent=m.telemetrySignals;
    $("mqttMessage").textContent=m.message;
    const c=await request("api/capabilities");
    signerReady=c.signerReady;
    telemetryConfigured=c.telemetryConfigured;
    confirmActions=c.confirmActions!==false;
    confirmSensitiveActions=c.confirmSensitiveActions!==false;
    $("signerBadge").textContent=signerReady?t("signer_active"):t("not_ready");
    $("signerBadge").className="pill "+(signerReady?"ok":"warn");
    if(!capsLoaded){
      catalogue=await request("api/profiles");
      for(const model of Object.keys(catalogue.models))
        $("telemetryModel").add(new Option(model+(model==="Model Y"?"":" ("+t("pkg_untested")+")"),model));
      for(const cmd of c.commands)$("commandSelect").add(new Option(t("command_"+cmd),cmd));
      for(const read of c.reads)$("readSelect").add(new Option(t("read_"+read),read));
      telemetryProfiles=c.telemetryProfiles||{everyday:c.telemetryFields};
      await loadModel();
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
async function work(button,task,onError=notice){
  if(busy)return;
  busy=true;
  const old=button.textContent;
  const selectWasDisabled=$("vehicleSelect").disabled;$("vehicleSelect").disabled=true;
  button.textContent=t("please_wait");button.disabled=true;
  $("login").disabled=true;$("refresh").disabled=true;$("vehicles").disabled=true;
  syncVehicleButtons();
  try{await task();}catch(e){onError(e.message,true);}
  finally{button.textContent=old;busy=false;if($("vehicleSelect").options.length>1) $("vehicleSelect").disabled=false; else $("vehicleSelect").disabled=selectWasDisabled;await status();}
}
$("register").onclick=async()=>{
  if(registrationBusy||!confirmAction(t("confirm_registration")))return;
  registrationBusy=true;$("register").disabled=true;
  try{const r=await request("api/register","POST");notice(r.message);}
  catch(e){notice(e.message,true);}
  finally{registrationBusy=false;await status();}
};
$("login").onclick=()=>work($("login"),async()=>{
  const r=await request("api/auth/start","POST");
  const url=new URL(r.url);
  if(url.origin!=="https://auth.tesla.com"||url.pathname!=="/oauth2/v3/authorize")throw new Error(t("invalid_sign_in_url"));
  $("loginLink").href=url.href;$("loginLink").hidden=false;
  notice(t("sign_in_prepared"));
});
$("refresh").onclick=()=>work($("refresh"),async()=>{await request("api/auth/refresh","POST");notice(t("token_refreshed"));});
$("vehicles").onclick=()=>work($("vehicles"),async()=>{
  const r=await request("api/vehicles","POST");
  const select=$("vehicleSelect");select.replaceChildren();
  select.add(new Option(t("select_vehicle"),""));
  for(const v of r){const o=new Option((v.name||"Tesla")+" · "+v.state+" · "+v.vin.slice(-6),v.vin);o.dataset.state=v.state;select.add(o);}
  if(r.length===1)select.value=r[0].vin;
  else if(pollPlan.enabled && r.some(v=>v.vin===pollPlan.vin))select.value=pollPlan.vin;
  displayState(select.selectedOptions[0]?.dataset.state);lastShown="";
  select.disabled=false;
  $("snapshot").hidden=true;
  notice(t("vehicles_found",r.length));
});
function displayState(state){
  $("vehicleState").textContent=({online:"Online",offline:"Offline",asleep:t("asleep"),unknown:t("unknown")})[state]||state||"–";
  $("vehicleState").style.color=state==="online"?"var(--green)":"var(--muted)";
}
$("vehicleSelect").onchange=()=>{$("snapshot").hidden=true;lastShown="";displayState($("vehicleSelect").selectedOptions[0]?.dataset.state);syncVehicleButtons();};
function format(v,suffix=""){return v===null||v===undefined?"–":typeof v==="number"?v.toLocaleString(t("locale"))+suffix:String(v)+suffix;}
function render(r){
  if(!r.available){$("snapshot").hidden=true;notice(t("no_local_data"));return;}
  const s=r.snapshot,d=s.data||{},charge=d.charge_state||{},climate=d.climate_state||{},vehicle=d.vehicle_state||{};
  lastShown=s.fetchedAt;
  $("snapshot").hidden=false;
  $("fetched").textContent=(s.source==="live"?t("live_request_prefix"):t("cache_request_prefix"))+date(s.fetchedAt);
  const returned=Object.keys(d).filter(key=>d[key]&&typeof d[key]==="object"&&!Array.isArray(d[key])&&(key.endsWith("_state")||["gui_settings","vehicle_config","charge_schedule_data","preconditioning_schedule_data","location_data"].includes(key)));
  const expected=s.requestedBlocks||[];
  const missing=expected.filter(key=>!returned.includes(key));
  $("requestedBlocks").hidden=expected.length===0;
  $("requestedBlocks").textContent=t("live_requested_blocks",expected.join(", "));
  $("returnedBlocks").textContent=t("live_returned_blocks",returned.join(", ")||t("live_no_blocks"));
  $("missingBlocks").hidden=missing.length===0;
  $("missingBlocks").textContent=t("live_missing_blocks",missing.join(", "));
  const items=[
    [t("battery_metric"),format(charge.battery_level," %")],
    [t("field_charging_state"),format(charge.charging_state)],
    [t("field_charger_power"),format(charge.charger_power," kW")],
    [t("inside_metric"),format(climate.inside_temp," °C")],
    [t("outside_metric"),format(climate.outside_temp," °C")],
    [t("lock_metric"),vehicle.locked===true?t("field_locked"):vehicle.locked===false?t("unlocked"):"–"]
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
$("fetch").onclick=()=>work($("fetch"),async()=>{render(await request("api/vehicles/"+getVin()+"/fetch","POST"));notice(t("cache_retrieved"));});
$("live").onclick=()=>{
  const block=$("liveBlock").value;
  const query=block?"?block="+encodeURIComponent(block):"";
  if(confirmAction(t("confirm_live")))work($("live"),async()=>{render(await request("api/vehicles/"+getVin()+"/live"+query,"POST"));notice(t("live_retrieved"));});
};
$("vehicleStatus").onclick=()=>work($("vehicleStatus"),async()=>{
  const r=await request("api/vehicles/"+getVin()+"/status","POST");
  displayState(r.state);notice(t("status_updated"));
});
$("wake").onclick=()=>{
  if(!confirmAction(t("confirm_wake")))return;
  work($("wake"),async()=>{
    const base="api/vehicles/"+getVin();
    let r=await request(base+"/wake","POST");
    displayState(r.state);notice(r.message);
    for(let i=0;r.state!=="online"&&i<6;i++){
      await new Promise(resolve=>setTimeout(resolve,10000));
      r=await request(base+"/status","POST");displayState(r.state);
    }
    if(r.state==="online"){render(await request(base+"/live","POST"));notice(t("wake_live_retrieved"));}
    else notice(t("wake_not_online"));
  });
};
$("pollStart").onclick=()=>{
  const minutes=Number($("pollInterval").value);
  const mode=$("pollMode").value;
  const min=mode==="wake_and_live"?30:1;
  if(!Number.isInteger(minutes)||minutes<min||minutes>60){notice(t("interval_invalid",min),true);return;}
  const extra=mode==="wake_and_live"?t("wake_extra"):"";
  if(!confirmAction(t("confirm_poll",minutes)+extra))return;
  work($("pollStart"),async()=>{
    await request("api/poll","POST",{enabled:true,vin:$("vehicleSelect").value,intervalMinutes:minutes,mode});
    notice(t("polls_enabled"));
  });
};
$("pollStop").onclick=()=>work($("pollStop"),async()=>{
  await request("api/poll","POST",{enabled:false,vin:"",intervalMinutes:5,mode:"live_when_online"});
  notice(t("polls_disabled"));
});
const commandExamples={
  actuate_trunk:{which_trunk:"rear"},set_charge_limit:{percent:80},set_charging_amps:{charging_amps:16},
  set_temps:{driver_temp:22,passenger_temp:22},remote_seat_heater_request:{seat_position:0,level:2},
  set_sentry_mode:{on:true},set_vehicle_name:{vehicle_name:"Model Y"},adjust_volume:{volume:3},
  schedule_software_update:{offset_sec:0},set_scheduled_charging:{enable:true,time:420}
};
function telemetryResult(data,submitted){
  const report=submitted?streamNotice:notice;
  const result=data?.response??data;
  const skipped=Object.entries(result?.skipped_vehicles??{})
    .filter(([,v])=>Array.isArray(v)?v.length>0:Boolean(v)).map(([key])=>key);
  if(skipped.length || result?.updated_vehicles===0){
    report(t("streaming_skipped")+(skipped.length?" ("+skipped.join(", ")+")":""),true);
  }else if(submitted)report(t("streaming_sent"));
  else if(result?.synced===true)report(t("streaming_synced"));
  else if(result?.limit_reached===true)report(t("streaming_limit"),true);
  else report(t("streaming_unconfirmed"),true);
}
function showOperation(data){$("operationResult").textContent=JSON.stringify(data,null,2);$("operationResult").hidden=false;}
function baseVehicle(){return "api/vehicles/"+getVin();}
$("commandSelect").onchange=()=>{
  $("commandParams").value=JSON.stringify(commandExamples[$("commandSelect").value]||{},null,2);syncVehicleButtons();
};
$("readSelect").onchange=()=>{
  const read=$("readSelect").value;
  $("readItemRow").hidden=read!=="service_history_visit";
  $("readPageRow").hidden=!["service_history","share_invites"].includes(read);
  $("readParameters").hidden=$("readItemRow").hidden&&$("readPageRow").hidden;
  syncVehicleButtons();
};
$("fleetStatus").onclick=()=>work($("fleetStatus"),async()=>showOperation(await request(baseVehicle()+"/fleet-status","POST")));
$("readEndpoint").onclick=()=>work($("readEndpoint"),async()=>{
  const read=$("readSelect").value;
  const query=new URLSearchParams();
  if(read==="service_history_visit")query.set("itemId",$("readItemId").value.trim());
  if(["service_history","share_invites"].includes(read))query.set("page",$("readPage").value);
  const suffix=query.size?"?"+query.toString():"";
  const result=await request(baseVehicle()+"/detail/"+encodeURIComponent(read)+suffix);
  showOperation(result);
  if(read==="fleet_telemetry_config")telemetryResult(result,false);
});
$("sendCommand").onclick=()=>{
  const cmd=$("commandSelect").value;
  let parameters;
  try{parameters=JSON.parse($("commandParams").value);if(!parameters||Array.isArray(parameters)||typeof parameters!=="object")throw new Error();}
  catch{notice(t("invalid_json_object"),true);return;}
  if(!confirmAction(t("confirm_send_command",t("command_"+cmd))))return;
  if(/erase|pin|remote_start|homelink|unlock|trunk|window|software_update|parental|speed_limit/.test(cmd)&&!confirmSensitive(t("confirm_sensitive_command")))return;
  work($("sendCommand"),async()=>{showOperation(await request(baseVehicle()+"/commands/"+encodeURIComponent(cmd),"POST",{parameters,confirmed:true}));notice(t("command_sent"));});
};
function updateProfileCount(){
  try{const fields=JSON.parse($("telemetryFields").value);$("profileCount").textContent=t("profile_count",Object.keys(fields).length);}
  catch{$("profileCount").textContent="";}
}
let catalogue, savedProfiles={}, profileRequest=0;
function streamNotice(message,error=false){
  const area=$("streamNotice");
  area.textContent=message;
  area.hidden=!message;
  area.classList.toggle("error",error);
}
function profileFields(){
  const data=JSON.parse($("telemetryFields").value);
  if(!data||Array.isArray(data)||typeof data!=="object"||!Object.keys(data).length)throw new Error();
  return data;
}
function preview(fields){
  $("telemetryFields").value=JSON.stringify(fields,null,2);
  updateProfileCount();
}
function resetChecks(label){
  for(const box of $("packageList").querySelectorAll("input"))box.checked=false;
  $("packageSummary").textContent=label;
  $("deleteProfile").hidden=true;
}
function applyPackages(){
  const fields={},labels=[];
  for(const box of $("packageList").querySelectorAll("input:checked")){
    Object.assign(fields,catalogue.packages[box.value]);
    labels.push(t("pkg_"+box.value));
  }
  $("packageSummary").textContent=labels.join(", ")||t("pkg_none");
  $("preset").value="";
  $("deleteProfile").hidden=true;
  preview(fields);
}
function togglePackages(checked){
  for(const box of $("packageList").querySelectorAll("input"))box.checked=checked;
  applyPackages();
}
function renderPresets(){
  const menu=$("preset");
  menu.replaceChildren(new Option(t("profile_custom"),""));
  const model=$("telemetryModel").value;
  menu.add(new Option("Tesla "+model+" - "+t("pkg_all"),"modelAll"));
  if(model==="Model Y")menu.add(new Option("Tesla Model Y - Standard","modelStandard"));
  for(const [key,label] of Object.entries({everyday:"everyday",baseClimate:"base_climate",extended:"extended",all:"all"}))
    menu.add(new Option(t("profile_"+label),key));
  for(const [name,fields] of Object.entries(savedProfiles)){
    const opt=new Option(name,"user:"+name);
    opt.disabled=!Object.keys(fields).length;
    menu.add(opt);
  }
}
function selectPreset(){
  const key=$("preset").value;
  if(!key)return;
  if(key==="modelAll"||key==="modelStandard"){
    for(const box of $("packageList").querySelectorAll("input"))
      box.checked=key==="modelAll"||box.value!=="fsd";
    applyPackages();
    $("preset").value=key;
    return;
  }
  const custom=key.startsWith("user:");
  resetChecks(t("pkg_none"));
  $("deleteProfile").hidden=!custom;
  preview(custom?savedProfiles[key.slice(5)]:telemetryProfiles[key]);
}
async function loadModel(){
  const model=$("telemetryModel").value,id=++profileRequest;
  $("modelWarning").hidden=model==="Model Y";
  $("modelTested").hidden=model!=="Model Y";
  $("packageList").replaceChildren();
  $("telemetryProfile").open=false;
  for(const key of catalogue.models[model]){
    const count=Object.keys(catalogue.packages[key]).length;
    if(!count)continue;
    const label=document.createElement("label"),box=document.createElement("input");
    box.type="checkbox";box.value=key;box.onchange=applyPackages;
    label.append(box,t("pkg_"+key)+" ("+count+")");
    $("packageList").append(label);
  }
  savedProfiles={};renderPresets();
  $("preset").value="everyday";selectPreset();
  try{
    const profiles=await request("api/profiles/saved?model="+encodeURIComponent(model));
    if(id!==profileRequest)return;
    const selected=$("preset").value;
    savedProfiles=profiles;renderPresets();$("preset").value=selected;
  }catch(e){if(id===profileRequest)streamNotice(e.message,true);}
}
async function editProfile(remove){
  const model=$("telemetryModel").value;
  if(remove&&!$("preset").value.startsWith("user:"))return;
  const name=remove?$("preset").value.slice(5):prompt(t("pkg_name"))?.trim();
  if(!name||(remove&&!confirm(t("pkg_remove"))))return;
  let fields=null;
  try{if(!remove)fields=profileFields();}
  catch{streamNotice(t("invalid_signal_intervals"),true);return;}
  const id=++profileRequest;
  try{
    const profiles=await request("api/profiles/"+(remove?"delete":"save"),"POST",{model,name,fields});
    if(id!==profileRequest)return;
    savedProfiles=profiles;renderPresets();resetChecks(t("pkg_none"));
    if(!remove){
      $("preset").value="user:"+name;selectPreset();streamNotice(t("pkg_saved"));
    }else streamNotice("");
  }catch(e){streamNotice(e.message,true);}
}
$("telemetryModel").onchange=loadModel;
$("preset").onchange=selectPreset;
$("checkAll").onclick=()=>togglePackages(true);
$("clearAll").onclick=()=>togglePackages(false);
$("saveProfile").onclick=()=>editProfile(false);
$("deleteProfile").onclick=()=>editProfile(true);
$("telemetryFields").oninput=()=>{
  resetChecks(t("pkg_none"));$("preset").value="";updateProfileCount();
};
$("configureTelemetry").onclick=()=>{
  let fields;
  try{fields=profileFields();}
  catch{streamNotice(t("invalid_signal_intervals"),true);return;}
  if(!confirmAction(t("confirm_streaming")))return;
  streamNotice("");
  work($("configureTelemetry"),async()=>{const result=await request(baseVehicle()+"/telemetry/configure","POST",{fields,confirmed:true});
    showOperation(result);
    telemetryResult(result,true);},streamNotice);
};
$("removeTelemetry").onclick=()=>{
  if(confirmAction(t("confirm_remove_streaming")))
    work($("removeTelemetry"),async()=>{
      streamNotice("");
      showOperation(await request(baseVehicle()+"/telemetry/delete","POST",{confirmed:true}));
      streamNotice(t("pkg_removed"));
    },streamNotice);
};
status();setInterval(()=>{if(!busy&&!registrationBusy)status();},5000);
