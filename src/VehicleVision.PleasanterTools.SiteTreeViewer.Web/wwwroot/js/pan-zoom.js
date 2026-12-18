// SVG のパン（ドラッグ）・ズーム（ホイール）・クリックの判定。ツリーと ER ビューで共通。
// ドラッグした時は、クリックとして扱わない。クリックと、フォーカス中の Enter・Space は onActivate に渡す。

/** (cx, cy) を中心に factor 倍にした位置と倍率（倍率は minK〜maxK に収める）。 */
export function zoomedTransform(t, factor, cx, cy, minK = 0.15, maxK = 2.5) {
  const k = Math.min(maxK, Math.max(minK, t.k * factor));
  const f = k / t.k;
  return { k, x: cx - (cx - t.x) * f, y: cy - (cy - t.y) * f };
}

/**
 * @param {object} o
 * @param {SVGSVGElement} o.svg
 * @param {string} o.worldId 動かす <g> の id（再描画を待たずに、位置だけ先に動かす）
 * @param {()=>{x:number,y:number,k:number}} o.getTransform
 * @param {(t:{x:number,y:number,k:number})=>void} o.setTransform
 * @param {(target:Element)=>void} o.onActivate
 * @param {()=>void} o.onChange 位置・倍率が変わった（省略描画の更新を予約する）
 * @param {(target:Element)=>{move:(dx:number,dy:number)=>void,end:()=>void}|null} [o.startTargetDrag] 対象の移動量と終了を受け取る処理
 */
export function attachPanZoom({ svg, worldId, getTransform, setTransform, onActivate, onChange, startTargetDrag, minK = 0.15, maxK = 2.5 }) {
  const apply = (t) => {
    setTransform(t);
    document.getElementById(worldId)?.setAttribute('transform', `translate(${t.x} ${t.y}) scale(${t.k})`);
    onChange();
  };
  let drag = null;
  const finish = () => {
    const current = drag;
    drag = null;
    svg.classList.remove('is-panning');
    if (current.moved) {
      current.targetDrag?.end();
    }
    return current;
  };
  svg.addEventListener('pointerdown', (e) => {
    if (e.button !== 0 || drag) {
      return;
    }
    const t = getTransform();
    drag = { id: e.pointerId, x: e.clientX, y: e.clientY, tx: t.x, ty: t.y, k: t.k, moved: false, target: e.target, targetDrag: startTargetDrag?.(e.target) };
  });
  svg.addEventListener('pointermove', (e) => {
    if (drag?.id !== e.pointerId) {
      return;
    }
    const dx = e.clientX - drag.x;
    const dy = e.clientY - drag.y;
    if (!drag.moved && Math.hypot(dx, dy) > 4) {
      drag.moved = true;
      svg.classList.add('is-panning');
      svg.setPointerCapture(e.pointerId);
    }
    if (drag.moved && drag.targetDrag) {
      drag.targetDrag.move(dx / drag.k, dy / drag.k);
    } else if (drag.moved) {
      apply({ ...getTransform(), x: drag.tx + dx, y: drag.ty + dy });
    }
  });
  svg.addEventListener('pointerup', (e) => {
    if (drag?.id !== e.pointerId) {
      return;
    }
    const { moved, target } = finish();
    if (!moved) {
      onActivate(target);
    }
    if (e.pointerId != null && svg.hasPointerCapture?.(e.pointerId)) {
      svg.releasePointerCapture(e.pointerId);
    }
  });
  const cancelDrag = (e) => {
    if (drag?.id === e.pointerId) {
      finish();
    }
  };
  svg.addEventListener('pointercancel', cancelDrag);
  svg.addEventListener('lostpointercapture', (e) => {
    if (e.target === svg) {
      cancelDrag(e);
    }
  });
  svg.addEventListener('pointerleave', (e) => {
    if (!drag?.moved) {
      cancelDrag(e);
    }
  });
  svg.addEventListener('wheel', (e) => {
    e.preventDefault();
    if (drag?.targetDrag) {
      return;
    }
    const r = svg.getBoundingClientRect();
    apply(zoomedTransform(getTransform(), e.deltaY < 0 ? 1.1 : 1 / 1.1, e.clientX - r.left, e.clientY - r.top, minK, maxK));
  }, { passive: false });
  svg.addEventListener('keydown', (e) => {
    if ((e.key === 'Enter' || e.key === ' ') && e.target !== svg) {
      e.preventDefault();
      onActivate(e.target);
    }
  });
  return {
    /** 表示の中心を基準に拡大・縮小する。 */
    zoomBy(factor) {
      const r = svg.getBoundingClientRect();
      apply(zoomedTransform(getTransform(), factor, r.width / 2, r.height / 2, minK, maxK));
    },
  };
}
