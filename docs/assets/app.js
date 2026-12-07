(function () {
  "use strict";

  const reducedMotion = window.matchMedia("(prefers-reduced-motion: reduce)");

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

  // 2. Scroll reveal fallback when CSS view() timeline is unsupported
  if (!CSS.supports("(animation-timeline: view()) and (animation-range: entry)") && !reducedMotion.matches) {
    const targets = document.querySelectorAll(".reveal-on-scroll");
    if ("IntersectionObserver" in window && targets.length) {
      const io = new IntersectionObserver(
        (entries) => {
          for (const entry of entries) {
            if (entry.isIntersecting) {
              entry.target.animate(
                [
                  { opacity: 0.35, transform: "translateY(22px)" },
                  { opacity: 1, transform: "translateY(0)" }
                ],
                { duration: 360, easing: "cubic-bezier(0.22, 1, 0.36, 1)", fill: "both" }
              );
              io.unobserve(entry.target);
            }
          }
        },
        { threshold: 0.12 }
      );
      targets.forEach((el) => io.observe(el));
    }
  }

  // 3. Connected Tablists (Trials showcase + Necromancy/Plugins showcase)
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

  // 4. Pointer-driven torchlight specular sheen on framed compendium painting
  const paintingFrame = document.querySelector(".painting-frame");
  if (paintingFrame && window.matchMedia("(hover: hover)").matches && !reducedMotion.matches) {
    paintingFrame.addEventListener("pointermove", (e) => {
      const r = paintingFrame.getBoundingClientRect();
      const x = ((e.clientX - r.left) / r.width) * 100;
      const y = ((e.clientY - r.top) / r.height) * 100;
      paintingFrame.style.setProperty("--mx", `${x.toFixed(1)}%`);
      paintingFrame.style.setProperty("--my", `${y.toFixed(1)}%`);
    });
  }

  // 5. Native <dialog> Lightbox Gallery (Prev/Next + keyboard navigation + Safari closedby fallback)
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
      if (group === "install") {
        const items = Array.from(document.querySelectorAll('.shot-btn[data-lightbox-group="install"]'));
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

  // 6. Atmospheric Ember & Spectral Mote Canvas (WCAG 2.2.2 pause control + reduced-motion)
  const canvas = document.getElementById("ember-canvas");
  const toggleBtn = document.getElementById("ember-toggle");
  if (canvas && toggleBtn) {
    const ctx = canvas.getContext("2d");
    const spectralSection = document.getElementById("plugins");
    let running = !reducedMotion.matches;
    let rafId = 0;
    let width = 0;
    let height = 0;
    let pointerX = -9999;
    let pointerY = -9999;

    const pauseLabel = toggleBtn.dataset.pauseLabel || "Pause embers";
    const resumeLabel = toggleBtn.dataset.resumeLabel || "Play embers";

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

    const COUNT = 38;
    const motes = Array.from({ length: COUNT }, () => ({
      x: Math.random() * (window.innerWidth || 1280),
      y: Math.random() * (window.innerHeight || 800),
      r: 1.1 + Math.random() * 2.1,
      vy: -(0.22 + Math.random() * 0.52),
      vx: (Math.random() - 0.5) * 0.25,
      alpha: 0.22 + Math.random() * 0.45,
      phase: Math.random() * Math.PI * 2,
      kind: Math.random() < 0.28 ? "gold" : "ember"
    }));

    function spectralFactor() {
      if (!spectralSection) return 0;
      const rect = spectralSection.getBoundingClientRect();
      const mid = window.innerHeight * 0.55;
      if (rect.top < mid && rect.bottom > mid * 0.3) return 1;
      return 0;
    }

    let spectralBlend = 0;

    function tick() {
      if (!running) return;
      ctx.clearRect(0, 0, width, height);
      const targetBlend = spectralFactor();
      spectralBlend += (targetBlend - spectralBlend) * 0.04;

      for (const m of motes) {
        m.phase += 0.018;
        let dx = m.vx + Math.sin(m.phase) * 0.16;
        let dy = m.vy;

        const distX = m.x - pointerX;
        const distY = m.y - pointerY;
        const distSq = distX * distX + distY * distY;
        if (distSq > 1 && distSq < 19600) {
          const force = (1 - Math.sqrt(distSq) / 140) * 0.65;
          dx += (distX / Math.sqrt(distSq)) * force;
          dy += (distY / Math.sqrt(distSq)) * force;
        }

        m.x += dx;
        m.y += dy;

        if (m.y < -12) {
          m.y = height + 10;
          m.x = Math.random() * width;
        }
        if (m.x < -12) m.x = width + 10;
        if (m.x > width + 12) m.x = -10;

        let color;
        if (m.kind === "gold") {
          color = `rgba(201, 162, 94, ${m.alpha.toFixed(2)})`;
        } else {
          const r = Math.round(218 * (1 - spectralBlend) + 91 * spectralBlend);
          const g = Math.round(78 * (1 - spectralBlend) + 168 * spectralBlend);
          const b = Math.round(52 * (1 - spectralBlend) + 160 * spectralBlend);
          color = `rgba(${r}, ${g}, ${b}, ${m.alpha.toFixed(2)})`;
        }

        ctx.beginPath();
        ctx.arc(m.x, m.y, m.r, 0, Math.PI * 2);
        ctx.fillStyle = color;
        ctx.fill();
      }
      rafId = window.requestAnimationFrame(tick);
    }

    function start() {
      running = true;
      updateToggleText();
      if (!rafId) rafId = window.requestAnimationFrame(tick);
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
