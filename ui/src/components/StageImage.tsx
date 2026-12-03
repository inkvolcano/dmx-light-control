import { useEffect, useRef, useState, type PointerEvent as RPointerEvent } from "react";
import { api, type StageImage } from "../api";
import { useT } from "../i18n";
import { Icon } from "./Icon";
import { toast } from "./Toast";

type Handle = "move" | "n" | "s" | "e" | "w" | "ne" | "nw" | "se" | "sw";
const HANDLES: Handle[] = ["nw", "n", "ne", "e", "se", "s", "sw", "w"];
const MIN = 0.03;

/** Places a picture of width/height px on a stage of sw/sh px: as large as fits, centred, aspect kept. */
export function fitImage(file: string, iw: number, ih: number, sw: number, sh: number, opacity = 0.6): StageImage {
  const aspect = (iw / Math.max(1, ih)) / (sw / Math.max(1, sh));   // picture width/height in stage fractions
  let w = 1, h = 1 / aspect;
  if (h > 1) { h = 1; w = aspect; }
  return { file, x: (1 - w) / 2, y: (1 - h) / 2, w, h, opacity };
}

/** Asks for a picture file, uploads it and fits it onto the stage. */
export function pickStageImage(stage: HTMLElement | null, current: StageImage | null | undefined, onDone?: () => void) {
  const input = document.createElement("input");
  input.type = "file";
  input.accept = ".png,.jpg,.jpeg,.webp,.gif,image/png,image/jpeg,image/webp,image/gif";
  input.onchange = async () => {
    const f = input.files?.[0];
    if (!f) return;
    try {
      const { file } = await api.uploadStageImage(f);
      const img = new Image();
      img.onload = async () => {
        const r = stage?.getBoundingClientRect();
        await api.stageImage(fitImage(file, img.naturalWidth, img.naturalHeight, r?.width ?? 16, r?.height ?? 9, current?.opacity ?? 0.6));
        onDone?.();
      };
      img.src = "api/stage/image/" + encodeURIComponent(file);
    } catch (e) { toast(String(e), false); }
  };
  input.click();
}

/**
 * The picture behind the lamps. Normally it only shows (clicks go through to the stage); in `editing` it can
 * be moved (drag it), scaled (corners keep its shape, Shift stretches) and stretched (the middle of each side).
 */
export function StageImageLayer({ img, editing, stage }: { img: StageImage; editing: boolean; stage: React.RefObject<HTMLDivElement | null> }) {
  const [live, setLive] = useState<StageImage>(img);
  // `last` = the newest place, also when pointerup comes before the last move was rendered (then `live` in up()
  // was a step behind, and the picture jumped back a little after letting go)
  const g = useRef<{ h: Handle; px: number; py: number; s: StageImage; shift: boolean; last: StageImage } | null>(null);
  useEffect(() => { if (!g.current) setLive(img); }, [img]);

  const rel = (e: RPointerEvent) => {
    const r = stage.current!.getBoundingClientRect();
    return { x: (e.clientX - r.left) / r.width, y: (e.clientY - r.top) / r.height };
  };
  const down = (e: RPointerEvent, h: Handle) => {
    if (!editing) return;
    e.stopPropagation(); e.preventDefault();
    try { (e.currentTarget as Element).setPointerCapture(e.pointerId); } catch { /* no capture: moves still arrive while over it */ }
    const p = rel(e);
    g.current = { h, px: p.x, py: p.y, s: live, shift: e.shiftKey, last: live };
  };
  const move = (e: RPointerEvent) => {
    const d = g.current;
    if (!d) return;
    const p = rel(e);
    const dx = p.x - d.px, dy = p.y - d.py, s = d.s;
    let { x, y, w, h } = s;
    if (d.h === "move") { x = s.x + dx; y = s.y + dy; }
    else {
      if (d.h.includes("e")) w = Math.max(MIN, s.w + dx);
      if (d.h.includes("w")) { w = Math.max(MIN, s.w - dx); x = s.x + s.w - w; }
      if (d.h.includes("s")) h = Math.max(MIN, s.h + dy);
      if (d.h.includes("n")) { h = Math.max(MIN, s.h - dy); y = s.y + s.h - h; }
      // a corner scales (shape kept); with Shift held it stretches freely
      if (d.h.length === 2 && !e.shiftKey) {
        const k = Math.max(w / s.w, h / s.h);
        w = Math.max(MIN, s.w * k); h = Math.max(MIN, s.h * k);
        if (d.h.includes("w")) x = s.x + s.w - w;
        if (d.h.includes("n")) y = s.y + s.h - h;
      }
    }
    d.last = { ...s, x, y, w, h };
    setLive(d.last);
  };
  const up = () => {
    const d = g.current;
    if (!d) return;
    g.current = null;
    if (d.last !== d.s) api.stageImage(d.last);   // a plain click saves nothing
  };
  // a cancelled pointer puts the picture back where it was
  const cancel = () => {
    const d = g.current;
    if (!d) return;
    g.current = null;
    setLive(d.s);
  };

  return (
    <div className={"stage-img" + (editing ? " editing" : "")}
      style={{ left: live.x * 100 + "%", top: live.y * 100 + "%", width: live.w * 100 + "%", height: live.h * 100 + "%" }}
      onPointerDown={(e) => down(e, "move")} onPointerMove={move} onPointerUp={up} onPointerCancel={cancel}>
      <img src={"api/stage/image/" + encodeURIComponent(live.file)} alt="" draggable={false} style={{ opacity: live.opacity }} />
      {editing && HANDLES.map((h) => <span key={h} className={"img-handle " + h} onPointerDown={(e) => down(e, h)} />)}
    </div>
  );
}

/** The buttons while the picture is being edited: how see-through, another picture, fit, remove, done. */
export function StageImageTools({ img, stage, onDone }: { img: StageImage; stage: React.RefObject<HTMLDivElement | null>; onDone: () => void }) {
  const t = useT();
  const [op, setOp] = useState(img.opacity);
  useEffect(() => setOp(img.opacity), [img.opacity]);
  const fit = () => {
    const el = new Image();
    el.onload = () => {
      const r = stage.current?.getBoundingClientRect();
      api.stageImage(fitImage(img.file, el.naturalWidth, el.naturalHeight, r?.width ?? 16, r?.height ?? 9, img.opacity));
    };
    el.src = "api/stage/image/" + encodeURIComponent(img.file);
  };
  return (
    <>
      <label className="img-opacity" title={t("stageImg.opacity")}>
        <Icon name="eye" size={14} />
        {/* the value from the slider itself: `op` can be a render behind when the pointer is let go */}
        <input type="range" min={5} max={100} value={Math.round(op * 100)} aria-label={t("stageImg.opacity")}
          onChange={(e) => setOp(+e.target.value / 100)}
          onPointerUp={(e) => api.stageImage({ ...img, opacity: +e.currentTarget.value / 100 })}
          onKeyUp={(e) => api.stageImage({ ...img, opacity: +e.currentTarget.value / 100 })} />
      </label>
      <button className="btn sm" onClick={fit} title={t("stageImg.fitHint")}>{t("stageImg.fit")}</button>
      <button className="btn sm" onClick={() => pickStageImage(stage.current, img)}>{t("stageImg.other")}</button>
      <button className="btn sm ghost danger icon-btn" title={t("stageImg.remove")} aria-label={t("stageImg.remove")}
        onClick={() => { api.stageImage(null); onDone(); toast(t("stageImg.removed")); }}><Icon name="trash" /></button>
      <button className="btn sm primary" onClick={onDone}>{t("stageImg.done")}</button>
    </>
  );
}
