"use strict";
const $=id=>document.getElementById(id);
let authenticated=false;
let busy=false;
let registrationBusy=false;
const API_HEADER={"X-Tesla-Service":"1"};
function notice(message,error=false){
  const n=$("notice");n.hidden=false;n.textContent=message;n.className=error?"error":"";
}
async function request(path,method="GET"){
  const response=await fetch(path,{method,headers:method==="POST"?API_HEADER:{},cache:"no-store"});
  let data;
  try{data=await response.json();}catch{throw new Error("Tesla Service nicht erreichbar. (HTTP "+response.status+")");}
  if(!response.ok)throw new Error(data?.error||("HTTP "+response.status));
  return data;
}
function date(value){if(!value)return "–";const d=new Date(value);return Number.isNaN(d.getTime())?"–":d.toLocaleString("de-AT");}
function syncVehicleButtons(){
  for(const id of ["local","fetch","live"])$(id).disabled=busy||!authenticated||!$("vehicleSelect").value;
}
async function status(){
  try{
    const s=await request("api/status");
    authenticated=s.authenticated;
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
    syncVehicleButtons();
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
  for(const v of r)select.add(new Option((v.name||"Tesla")+" · "+v.state+" · "+v.vin.slice(-6),v.vin));
  if(r.length===1)select.value=r[0].vin;
  select.disabled=false;
  $("snapshot").hidden=true;
  notice(r.length+" Fahrzeug(e) gefunden.");
});
$("vehicleSelect").onchange=()=>{$("snapshot").hidden=true;syncVehicleButtons();};
function format(v,suffix=""){return v===null||v===undefined?"–":typeof v==="number"?v.toLocaleString("de-AT")+suffix:String(v)+suffix;}
function render(r){
  if(!r.available){$("snapshot").hidden=true;notice("Noch keine lokalen Fahrzeugdaten vorhanden.");return;}
  const s=r.snapshot,d=s.data||{},charge=d.charge_state||{},climate=d.climate_state||{},vehicle=d.vehicle_state||{};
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
status();setInterval(()=>{if(!busy&&!registrationBusy)status();},5000);
