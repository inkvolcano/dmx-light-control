import { useEffect, useState } from "react";
import { api } from "../api";
import { useT } from "../i18n";
import { useShow } from "../store";
import { Icon } from "./Icon";

/** Save and open named shows, start a new one, download/restore a backup. */
export function ShowsCard() {
  const t = useT();
  const { full } = useShow();
  const [shows, setShows] = useState<{ name: string; modified: string }[]>([]);
  const [name, setName] = useState(full!.name ?? "");
  const [msg, setMsg] = useState<string | null>(null);
  const refresh = () => api.shows().then(setShows).catch(() => {});
  useEffect(() => { refresh(); }, []);
  useEffect(() => setName(full!.name ?? ""), [full!.name]);

  // every call can fail (locked with a PIN, app gone): show why instead of an unhandled rejection and no feedback
  const attempt = async (fn: () => Promise<unknown>, ok?: string) => {
    try { await fn(); if (ok) setMsg(ok); refresh(); } catch (e) { setMsg(String(e)); }
  };
  const saveAs = () => attempt(() => api.saveShow(name.trim() || "Show"), "✓ " + t("shows.saved"));
  const open = (n: string) => { if (confirm(t("shows.confirmOpen", { name: n }))) attempt(() => api.openShow(n), t("shows.opened", { name: n })); };
  const restore = async (file: File) => {
    try { await api.restore(file); setMsg("✓ " + t("shows.restored")); refresh(); }
    catch (e) { setMsg(String(e)); }
  };

  return (
    <div className="card stack">
      <h2><Icon name="save" /> {t("shows.title")}</h2>
      <p className="hint">{t("shows.current")}: <b>{full!.name ?? t("shows.unsaved")}</b> · {t("shows.autosave")}</p>
      <div className="row" style={{ flexWrap: "nowrap" }}>
        <input className="input" style={{ flex: 1 }} value={name} placeholder={t("shows.name")} onChange={(e) => setName(e.target.value)} />
        <button className="btn primary" onClick={saveAs}><Icon name="save" /> {t("shows.saveAs")}</button>
      </div>
      {shows.length > 0 && (
        <div className="show-list">
          {shows.map((s) => (
            <div key={s.name} className="show-row">
              <b className="grow ellipsis">{s.name}</b>
              <span className="muted">{new Date(s.modified).toLocaleString()}</span>
              <button className="btn sm" onClick={() => open(s.name)}>{t("shows.open")}</button>
              <button className="btn sm ghost danger icon-btn" title={t("scenes.delete")} aria-label={t("scenes.delete")}
                onClick={() => { if (confirm(t("shows.confirmDelete", { name: s.name }))) attempt(() => api.removeShow(s.name)); }}><Icon name="trash" /></button>
            </div>
          ))}
        </div>
      )}
      <div className="row">
        <button className="btn" onClick={() => { if (confirm(t("shows.confirmNew"))) attempt(() => api.newShow()); }}><Icon name="plus" /> {t("shows.new")}</button>
        <a className="btn" href="api/backup"><Icon name="upload" /> {t("shows.backup")}</a>
        <label className="btn">
          {t("shows.restore")}
          <input type="file" accept=".zip,.json" style={{ display: "none" }} onChange={(e) => { const f = e.target.files?.[0]; if (f && confirm(t("shows.confirmRestore"))) restore(f); e.target.value = ""; }} />
        </label>
      </div>
      <p className="hint">{t("shows.hint")}</p>
      {msg && <span className="muted">{msg}</span>}
    </div>
  );
}
