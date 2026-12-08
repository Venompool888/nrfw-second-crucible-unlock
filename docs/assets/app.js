(function () {
  "use strict";

  const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");
  const supportsHover = window.matchMedia("(hover: hover)");

  // 1. Header scroll & progress bar fallback for browsers without CSS scroll-driven animations
  const header = document.querySelector(".site-header");
  const progressBar = document.querySelector(".scroll-progress");
  const supportsScrollTimeline = CSS.supports("(animation-timeline: scroll()) and (animation-range: 0% 100%)");
  if ((header || progressBar) && !supportsScrollTimeline) {
    const syncScrollUI = () => {
      if (header) {
        header.classList.toggle("is-scrolled", window.scrollY > 40);
      }
      if (progressBar && !reducedMotion.matches) {
        const scrollable = document.documentElement.scrollHeight - window.innerHeight;
        const pct = scrollable > 0 ? Math.min(1, Math.max(0, window.scrollY / scrollable)) : 0;
        progressBar.style.transform = `scaleX(${pct.toFixed(4)})`;
      }
    };
    syncScrollUI();
    window.addEventListener("scroll", syncScrollUI, { passive: true });
  }

  // 1b. Active section highlight in top navigation
  const navLinks = Array.from(document.querySelectorAll('.header-links a[href^="#"]'));
  if ("IntersectionObserver" in window && navLinks.length) {
    const sectionMap = new Map();
    navLinks.forEach((link) => {
      const target = document.getElementById(link.getAttribute("href").slice(1));
      if (target) sectionMap.set(target, link);
    });
    const navObserver = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          if (entry.isIntersecting) {
            navLinks.forEach((l) => l.removeAttribute("aria-current"));
            const active = sectionMap.get(entry.target);
            if (active) active.setAttribute("aria-current", "location");
          }
        }
      },
      { rootMargin: "-35% 0px -55% 0px" }
    );
    sectionMap.forEach((_, sec) => navObserver.observe(sec));
  }

  // 1c. Dual-Atmosphere Hero Scene Switcher & Smooth Parallax
  const hero = document.getElementById("top");
  const sceneButtons = Array.from(document.querySelectorAll("[data-scene-btn]"));
  if (hero && sceneButtons.length) {
    sceneButtons.forEach((btn) => {
      btn.addEventListener("click", () => {
        const scene = btn.dataset.sceneBtn;
        if (!scene) return;
        hero.dataset.activeScene = scene;
        sceneButtons.forEach((b) => b.setAttribute("aria-pressed", String(b === btn)));
      });
    });
  }

  if (hero && supportsHover.matches && !reducedMotion.matches) {
    let targetX = 0;
    let targetY = 0;
    let curX = 0;
    let curY = 0;
    let parallaxRaf = 0;

    function tickParallax() {
      curX += (targetX - curX) * 0.08;
      curY += (targetY - curY) * 0.08;
      hero.style.setProperty("--px", `${curX.toFixed(2)}px`);
      hero.style.setProperty("--py", `${curY.toFixed(2)}px`);
      if (Math.abs(targetX - curX) > 0.05 || Math.abs(targetY - curY) > 0.05) {
        parallaxRaf = window.requestAnimationFrame(tickParallax);
      } else {
        parallaxRaf = 0;
      }
    }

    hero.addEventListener(
      "pointermove",
      (e) => {
        const rect = hero.getBoundingClientRect();
        const nx = (e.clientX - rect.left) / (rect.width || 1) - 0.5;
        const ny = (e.clientY - rect.top) / (rect.height || 1) - 0.5;
        targetX = -nx * 18;
        targetY = -ny * 12;
        if (!parallaxRaf) parallaxRaf = window.requestAnimationFrame(tickParallax);
      },
      { passive: true }
    );

    hero.addEventListener(
      "pointerleave",
      () => {
        targetX = 0;
        targetY = 0;
        if (!parallaxRaf) parallaxRaf = window.requestAnimationFrame(tickParallax);
      },
      { passive: true }
    );
  }

  // 2. Fail-Safe Sub-Block Scroll Reveal (never leaves any visible or tall section stuck dimmed)
  const revealTargets = Array.from(document.querySelectorAll("[data-reveal]"));
  if (revealTargets.length && !reducedMotion.matches && "IntersectionObserver" in window) {
    const revealEl = (el) => {
      el.classList.remove("reveal-pending");
      el.classList.add("is-revealed");
    };

    const viewportLimit = window.innerHeight * 0.96;
    const pending = [];
    for (const el of revealTargets) {
      const rect = el.getBoundingClientRect();
      if (rect.top <= viewportLimit) {
        revealEl(el);
      } else {
        el.classList.add("reveal-pending");
        pending.push(el);
      }
    }

    if (pending.length) {
      const revealIO = new IntersectionObserver(
        (entries) => {
          for (const entry of entries) {
            if (entry.isIntersecting || entry.boundingClientRect.top <= window.innerHeight) {
              revealEl(entry.target);
              revealIO.unobserve(entry.target);
            }
          }
        },
        { threshold: 0.04, rootMargin: "0px 0px -24px 0px" }
      );
      pending.forEach((el) => revealIO.observe(el));

      // Safety sweep when reaching bottom or jumping via hash links
      const sweepReveals = () => {
        const vh = window.innerHeight;
        for (const el of pending) {
          if (el.classList.contains("is-revealed")) continue;
          const r = el.getBoundingClientRect();
          if (r.top <= vh * 0.98) {
            revealEl(el);
            revealIO.unobserve(el);
          }
        }
      };
      window.addEventListener("scroll", sweepReveals, { passive: true });
      window.addEventListener("hashchange", () => window.setTimeout(sweepReveals, 80));
    }
  } else {
    revealTargets.forEach((el) => el.classList.add("is-revealed"));
  }

  // 3. Connected Tablists (Trials showcase + Necromancy/Plugins showcase with theme tinting)
  const pluginsSection = document.getElementById("plugins");
  let activePluginTheme = "necro";

  function initTablist(root) {
    const tabs = Array.from(root.querySelectorAll('[role="tab"]'));
    const panels = tabs.map((t) => document.getElementById(t.getAttribute("aria-controls"))).filter(Boolean);
    const artworkImg = root.querySelector("[data-stage-art]");
    const artworkCap = root.querySelector("[data-stage-cap]");
    const artworkBtn = root.querySelector("[data-stage-zoom]");

    function activate(tab, moveFocus) {
      tabs.forEach((t) => t.setAttribute("aria-selected", String(t === tab)));
      panels.forEach((p) => {
        p.hidden = p.id !== tab.getAttribute("aria-controls");
      });

      if (tab.dataset.theme && root === pluginsSection) {
        activePluginTheme = tab.dataset.theme;
        pluginsSection.dataset.pluginTheme = activePluginTheme;
      }

      if (artworkImg && tab.dataset.art) {
        artworkImg.classList.remove("is-switching");
        void artworkImg.offsetWidth;
        artworkImg.src = tab.dataset.art;
        artworkImg.alt = tab.dataset.alt || "";
        artworkImg.classList.add("is-switching");
      }
      if (artworkCap && tab.dataset.caption) {
        artworkCap.textContent = tab.dataset.caption;
      }
      if (artworkBtn && tab.dataset.art) {
        artworkBtn.dataset.lightboxSrc = tab.dataset.art;
        artworkBtn.dataset.lightboxTitle = tab.dataset.caption || tab.textContent.trim();
        artworkBtn.dataset.lightboxAlt = tab.dataset.alt || "";
      }

      if (moveFocus) {
        tab.focus();
      }
    }

    tabs.forEach((tab, idx) => {
      tab.addEventListener("click", () => activate(tab, false));
      tab.addEventListener("keydown", (e) => {
        let nextIdx = -1;
        if (e.key === "ArrowRight") nextIdx = (idx + 1) % tabs.length;
        else if (e.key === "ArrowLeft") nextIdx = (idx - 1 + tabs.length) % tabs.length;
        else if (e.key === "Home") nextIdx = 0;
        else if (e.key === "End") nextIdx = tabs.length - 1;
        if (nextIdx !== -1) {
          e.preventDefault();
          activate(tabs[nextIdx], true);
        }
      });
    });
  }

  document.querySelectorAll("[data-tab-root]").forEach(initTablist);

  // 4. Smooth rAF 3D Perspective Tilt & Torchlight Sheen on Compendium Painting
  const paintingFrame = document.querySelector(".painting-frame");
  if (paintingFrame && supportsHover.matches && !reducedMotion.matches) {
    let aimRx = 0;
    let aimRy = 0;
    let curRx = 0;
    let curRy = 0;
    let tiltRaf = 0;

    function tickTilt() {
      curRx += (aimRx - curRx) * 0.14;
      curRy += (aimRy - curRy) * 0.14;
      paintingFrame.style.setProperty("--rx", `${curRx.toFixed(2)}deg`);
      paintingFrame.style.setProperty("--ry", `${curRy.toFixed(2)}deg`);
      if (Math.abs(aimRx - curRx) > 0.02 || Math.abs(aimRy - curRy) > 0.02) {
        tiltRaf = window.requestAnimationFrame(tickTilt);
      } else {
        tiltRaf = 0;
      }
    }

    paintingFrame.addEventListener("pointermove", (e) => {
      const r = paintingFrame.getBoundingClientRect();
      const px = (e.clientX - r.left) / (r.width || 1);
      const py = (e.clientY - r.top) / (r.height || 1);
      paintingFrame.style.setProperty("--mx", `${(px * 100).toFixed(1)}%`);
      paintingFrame.style.setProperty("--my", `${(py * 100).toFixed(1)}%`);
      aimRy = (px - 0.5) * 6;
      aimRx = -(py - 0.5) * 5;
      if (!tiltRaf) tiltRaf = window.requestAnimationFrame(tickTilt);
    });

    paintingFrame.addEventListener("pointerleave", () => {
      aimRx = 0;
      aimRy = 0;
      if (!tiltRaf) tiltRaf = window.requestAnimationFrame(tickTilt);
    });
  }

  // 5. Native <dialog> Lightbox Gallery (compendium / mediakit / install groups)
  const lightbox = document.getElementById("lightbox");
  const lightboxImg = document.getElementById("lightbox-img");
  const lightboxTitle = document.getElementById("lightbox-title");
  const lightboxPrev = document.getElementById("lightbox-prev");
  const lightboxNext = document.getElementById("lightbox-next");
  const lightboxCounter = document.getElementById("lightbox-counter");

  if (lightbox && lightboxImg && lightboxTitle) {
    let gallery = [];
    let currentIndex = 0;

    function buildGallery(trigger) {
      const group = trigger.dataset.lightboxGroup;
      if (group === "install" || group === "mediakit") {
        const items = Array.from(document.querySelectorAll(`[data-lightbox-group="${group}"]`));
        return {
          items: items.map((el) => ({
            src: el.dataset.lightboxSrc,
            title: el.dataset.lightboxTitle || "",
            alt: el.dataset.lightboxAlt || el.dataset.lightboxTitle || ""
          })),
          index: Math.max(0, items.indexOf(trigger))
        };
      }
      if (group === "compendium") {
        const trialTabs = Array.from(document.querySelectorAll('#trials [role="tab"][data-art]'));
        const items = trialTabs.map((tab) => ({
          src: tab.dataset.art,
          title: (tab.dataset.caption || tab.textContent.trim()).replace(/（点击放大）|\(click to zoom\)/g, "").trim(),
          alt: tab.dataset.alt || ""
        }));
        const activeSrc = trigger.dataset.lightboxSrc;
        const foundIdx = items.findIndex((item) => item.src === activeSrc);
        return { items, index: foundIdx >= 0 ? foundIdx : 0 };
      }
      return {
        items: [
          {
            src: trigger.dataset.lightboxSrc,
            title: trigger.dataset.lightboxTitle || "",
            alt: trigger.dataset.lightboxAlt || trigger.dataset.lightboxTitle || ""
          }
        ],
        index: 0
      };
    }

    function showSlide(nextIdx) {
      if (!gallery.length) return;
      currentIndex = (nextIdx + gallery.length) % gallery.length;
      const item = gallery[currentIndex];
      lightboxImg.src = item.src;
      lightboxImg.alt = item.alt;
      lightboxTitle.textContent = item.title;
      const hasMulti = gallery.length > 1;
      if (lightboxPrev) lightboxPrev.hidden = !hasMulti;
      if (lightboxNext) lightboxNext.hidden = !hasMulti;
      if (lightboxCounter) {
        lightboxCounter.textContent = hasMulti ? `${currentIndex + 1} / ${gallery.length}` : "";
      }
    }

    document.addEventListener("click", (e) => {
      const trigger = e.target.closest("[data-lightbox-src]");
      if (!trigger) return;
      const built = buildGallery(trigger);
      gallery = built.items;
      showSlide(built.index);
      lightbox.showModal();
    });

    if (lightboxPrev) lightboxPrev.addEventListener("click", () => showSlide(currentIndex - 1));
    if (lightboxNext) lightboxNext.addEventListener("click", () => showSlide(currentIndex + 1));

    lightbox.addEventListener("keydown", (e) => {
      if (!lightbox.open || gallery.length < 2) return;
      if (e.key === "ArrowLeft") {
        e.preventDefault();
        showSlide(currentIndex - 1);
      } else if (e.key === "ArrowRight") {
        e.preventDefault();
        showSlide(currentIndex + 1);
      }
    });

    if (!("closedBy" in HTMLDialogElement.prototype)) {
      const outside = (e) => {
        const r = lightbox.getBoundingClientRect();
        return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
      };
      let pressedOutside = false;
      lightbox.addEventListener("pointerdown", (e) => {
        pressedOutside = outside(e);
      });
      lightbox.addEventListener("pointerup", (e) => {
        if (pressedOutside && outside(e)) lightbox.close();
      });
    }
  }

  // 5b. One-click copy helper for save backup path and config keys
  const copyStatus = document.getElementById("copy-status");
  document.querySelectorAll(".copy-btn[data-copy]").forEach((btn) => {
    const origHTML = btn.innerHTML;
    let resetTimer = 0;

    async function writeText(value) {
      if (navigator.clipboard && navigator.clipboard.writeText) {
        await navigator.clipboard.writeText(value);
        return;
      }
      const ta = document.createElement("textarea");
      ta.value = value;
      ta.setAttribute("readonly", "");
      ta.style.position = "fixed";
      ta.style.opacity = "0";
      document.body.appendChild(ta);
      ta.select();
      document.execCommand("copy");
      ta.remove();
    }

    btn.addEventListener("click", async () => {
      const text = btn.dataset.copy;
      if (!text) return;
      try {
        await writeText(text);
        const copiedLabel = btn.dataset.copiedLabel || "Copied";
        btn.textContent = copiedLabel;
        btn.dataset.copied = "true";
        if (copyStatus) copyStatus.textContent = copiedLabel;
        window.clearTimeout(resetTimer);
        resetTimer = window.setTimeout(() => {
          btn.innerHTML = origHTML;
          delete btn.dataset.copied;
          if (copyStatus) copyStatus.textContent = "";
        }, 2200);
      } catch (_) {
        // Ignore clipboard denial silently
      }
    });
  });

  // 5c. Legacy Popover fallback for browsers lacking HTMLElement.prototype.popover
  if (!Object.hasOwn(HTMLElement.prototype, "popover")) {
    const cards = Array.from(document.querySelectorAll("[popover].item-card"));
    function closeAllCards() {
      cards.forEach((c) => c.classList.remove("is-open"));
    }
    document.addEventListener("click", (e) => {
      const trigger = e.target.closest("[popovertarget]");
      if (trigger) {
        const target = document.getElementById(trigger.getAttribute("popovertarget"));
        if (!target) return;
        const action = trigger.getAttribute("popovertargetaction");
        const willOpen = action !== "hide" && !target.classList.contains("is-open");
        closeAllCards();
        if (willOpen) target.classList.add("is-open");
        return;
      }
      if (!e.target.closest("[popover].item-card")) closeAllCards();
    });
    document.addEventListener("keydown", (e) => {
      if (e.key === "Escape") closeAllCards();
    });
  }

  // 5d. Illuminated Install Ritual Spine & Active Diamond Level Crests
  const stepsList = document.querySelector(".steps-list");
  const stepsRailFill = document.querySelector(".steps-rail-fill");
  const stepItems = Array.from(document.querySelectorAll(".step-item"));
  if (stepsList && stepItems.length) {
    const syncRitualSpine = () => {
      const rect = stepsList.getBoundingClientRect();
      const focusY = window.innerHeight * 0.56;
      const pct = Math.min(1, Math.max(0, (focusY - rect.top) / (rect.height || 1)));
      if (stepsRailFill && !reducedMotion.matches) {
        stepsRailFill.style.transform = `scaleY(${pct.toFixed(4)})`;
      } else if (stepsRailFill) {
        stepsRailFill.style.transform = "scaleY(1)";
      }
      stepItems.forEach((item) => {
        const ir = item.getBoundingClientRect();
        item.dataset.active = String(ir.top <= window.innerHeight * 0.68);
      });
    };
    syncRitualSpine();
    window.addEventListener("scroll", syncRitualSpine, { passive: true });
    window.addEventListener("resize", syncRitualSpine, { passive: true });
  }

  // 6. Multi-Biome 60fps Atmospheric Ember & Spectral Mote Canvas (pre-rendered sprites)
  const canvas = document.getElementById("ember-canvas");
  const toggleBtn = document.getElementById("ember-toggle");
  if (canvas && toggleBtn) {
    const ctx = canvas.getContext("2d");
    const versionsSection = document.getElementById("versions");
    const installSection = document.getElementById("install");
    let running = !reducedMotion.matches;
    let rafId = 0;
    let width = 0;
    let height = 0;
    let pointerX = -9999;
    let pointerY = -9999;

    const pauseLabel = toggleBtn.dataset.pauseLabel || "Pause embers";
    const resumeLabel = toggleBtn.dataset.resumeLabel || "Play embers";

    function createGlowSprite(r, g, b, coreA) {
      const size = 48;
      const off = document.createElement("canvas");
      off.width = size;
      off.height = size;
      const octx = off.getContext("2d");
      const half = size / 2;
      const grad = octx.createRadialGradient(half, half, 0, half, half, half);
      grad.addColorStop(0, `rgba(255, 248, 232, ${coreA})`);
      grad.addColorStop(0.24, `rgba(${r}, ${g}, ${b}, ${Math.min(1, coreA * 0.92).toFixed(2)})`);
      grad.addColorStop(0.58, `rgba(${r}, ${g}, ${b}, 0.24)`);
      grad.addColorStop(1, `rgba(${r}, ${g}, ${b}, 0)`);
      octx.fillStyle = grad;
      octx.fillRect(0, 0, size, size);
      return off;
    }

    const sprites = {
      crimson: createGlowSprite(224, 72, 46, 0.95),
      gold: createGlowSprite(216, 170, 92, 0.9),
      spectral: createGlowSprite(95, 192, 182, 0.9),
      echo: createGlowSprite(192, 74, 96, 0.9),
      spectre: createGlowSprite(174, 218, 240, 0.88),
      sunbeam: createGlowSprite(234, 188, 108, 0.92),
      ash: createGlowSprite(186, 178, 164, 0.42)
    };

    function updateToggleText() {
      toggleBtn.textContent = running ? pauseLabel : resumeLabel;
    }

    function resize() {
      const dpr = Math.min(window.devicePixelRatio || 1, 2);
      width = window.innerWidth;
      height = window.innerHeight;
      canvas.width = Math.floor(width * dpr);
      canvas.height = Math.floor(height * dpr);
      ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    }

    const isMobile = () => (window.innerWidth || 1280) < 900;
    const MAX_COUNT = 54;
    const motes = Array.from({ length: MAX_COUNT }, (_, idx) => {
      const layer = idx % 3; // 0 = distant bokeh, 1 = mid bright spark, 2 = foreground/ash
      const scale = layer === 0 ? 1.8 : layer === 1 ? 1.0 : 1.35;
      return {
        x: Math.random() * (window.innerWidth || 1280),
        y: Math.random() * (window.innerHeight || 800),
        size: (8 + Math.random() * 14) * scale,
        vy: -(layer === 0 ? 0.14 + Math.random() * 0.22 : 0.28 + Math.random() * 0.55),
        vx: (Math.random() - 0.5) * 0.24,
        alpha: layer === 0 ? 0.22 + Math.random() * 0.22 : 0.36 + Math.random() * 0.44,
        phase: Math.random() * Math.PI * 2,
        freq: 0.014 + Math.random() * 0.015,
        kind: layer === 0 && idx % 6 === 0 ? "ash" : idx % 3 === 0 ? "accent" : "primary"
      };
    });

    function detectBiomeWeights() {
      const mid = window.innerHeight * 0.52;
      if (pluginsSection) {
        const pr = pluginsSection.getBoundingClientRect();
        if (pr.top < mid && pr.bottom > mid * 0.35) {
          return { forge: 0, spectral: 1, sun: 0 };
        }
      }
      if (versionsSection) {
        const vr = versionsSection.getBoundingClientRect();
        if (vr.top < mid && vr.bottom > mid * 0.35) {
          return { forge: 0.2, spectral: 0, sun: 0.8 };
        }
      }
      if (installSection) {
        const ir = installSection.getBoundingClientRect();
        if (ir.top < mid) {
          return { forge: 0.55, spectral: 0, sun: 0.45 };
        }
      }
      return { forge: 1, spectral: 0, sun: 0 };
    }

    let curForge = 1;
    let curSpectral = 0;
    let curSun = 0;

    function tick() {
      if (!running || document.hidden) {
        rafId = 0;
        return;
      }
      ctx.clearRect(0, 0, width, height);
      const target = detectBiomeWeights();
      curForge += (target.forge - curForge) * 0.045;
      curSpectral += (target.spectral - curSpectral) * 0.045;
      curSun += (target.sun - curSun) * 0.045;

      const activeCount = isMobile() ? 28 : MAX_COUNT;
      const specSprite =
        activePluginTheme === "echo"
          ? sprites.echo
          : activePluginTheme === "spectre"
            ? sprites.spectre
            : sprites.spectral;

      for (let i = 0; i < activeCount; i++) {
        const m = motes[i];
        m.phase += m.freq;
        let dx = m.vx + Math.sin(m.phase) * 0.18;
        let dy = m.vy;

        const distX = m.x - pointerX;
        const distY = m.y - pointerY;
        const distSq = distX * distX + distY * distY;
        if (distSq > 1 && distSq < 22500) {
          const dist = Math.sqrt(distSq);
          const force = (1 - dist / 150) * 0.72;
          dx += (distX / dist) * force;
          dy += (distY / dist) * force;
        }

        m.x += dx;
        m.y += dy;

        if (m.y < -24) {
          m.y = height + 20;
          m.x = Math.random() * width;
        }
        if (m.x < -24) m.x = width + 20;
        if (m.x > width + 24) m.x = -20;

        const pulse = 0.82 + Math.sin(m.phase * 1.4) * 0.18;
        const drawX = m.x - m.size * 0.5;
        const drawY = m.y - m.size * 0.5;

        if (m.kind === "ash") {
          ctx.globalAlpha = m.alpha * pulse;
          ctx.drawImage(sprites.ash, drawX, drawY, m.size, m.size);
        } else if (m.kind === "accent") {
          if (curSpectral > 0.05) {
            ctx.globalAlpha = m.alpha * pulse * curSpectral;
            ctx.drawImage(specSprite, drawX, drawY, m.size, m.size);
          }
          if (1 - curSpectral > 0.05) {
            ctx.globalAlpha = m.alpha * pulse * (1 - curSpectral);
            ctx.drawImage(sprites.gold, drawX, drawY, m.size, m.size);
          }
        } else {
          if (curForge > 0.04) {
            ctx.globalAlpha = m.alpha * pulse * curForge;
            ctx.drawImage(sprites.crimson, drawX, drawY, m.size, m.size);
          }
          if (curSpectral > 0.04) {
            ctx.globalAlpha = m.alpha * pulse * curSpectral;
            ctx.drawImage(specSprite, drawX, drawY, m.size, m.size);
          }
          if (curSun > 0.04) {
            ctx.globalAlpha = m.alpha * pulse * curSun;
            ctx.drawImage(sprites.sunbeam, drawX, drawY, m.size, m.size);
          }
        }
      }
      ctx.globalAlpha = 1;
      rafId = window.requestAnimationFrame(tick);
    }

    function start() {
      running = true;
      updateToggleText();
      if (!rafId && !document.hidden) rafId = window.requestAnimationFrame(tick);
    }

    function stop() {
      running = false;
      updateToggleText();
      if (rafId) {
        window.cancelAnimationFrame(rafId);
        rafId = 0;
      }
      ctx.clearRect(0, 0, width, height);
    }

    resize();
    updateToggleText();
    window.addEventListener("resize", resize, { passive: true });
    document.addEventListener("visibilitychange", () => {
      if (!document.hidden && running && !rafId) {
        rafId = window.requestAnimationFrame(tick);
      }
    });
    window.addEventListener(
      "pointermove",
      (e) => {
        pointerX = e.clientX;
        pointerY = e.clientY;
      },
      { passive: true }
    );
    window.addEventListener(
      "pointerleave",
      () => {
        pointerX = -9999;
        pointerY = -9999;
      },
      { passive: true }
    );

    toggleBtn.addEventListener("click", () => {
      if (running) stop();
      else start();
    });

    if (running) start();
  }
})();
