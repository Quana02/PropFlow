export function scrollContentToStart(content) {
  content.scrollTop = 0;
}

export function initialize(icon, temperature, description, date, clock, period, header, profile) {
  const defaultZone = "Asia/Ho_Chi_Minh";
  let zone, dateFormatter, hourFormatter;
  let disposed = false;
  let weatherRequest;

  function capitalize(text) {
    return text.charAt(0).toUpperCase() + text.slice(1);
  }

  function formatTimeParts(now) {
    // hourFormatter với hourCycle "h12" trả về dạng "9:12 CH" hoặc "9:12 SA"
    // (vi-VN dùng SA/CH thay vì AM/PM). Tách phần giờ:phút và phần buổi ra riêng.
    const parts = hourFormatter.formatToParts(now);
    const hour = parts.find(p => p.type === "hour")?.value ?? "--";
    const minute = parts.find(p => p.type === "minute")?.value ?? "--";
    const dayPeriod = parts.find(p => p.type === "dayPeriod")?.value ?? "";
    const normalizedPeriod = dayPeriod.toUpperCase().includes("CH") ? "PM"
      : dayPeriod.toUpperCase().includes("SA") ? "AM"
        : dayPeriod.toUpperCase();
    return { time: `${hour.padStart(2, "0")}:${minute}`, period: normalizedPeriod };
  }

  function updateClock() {
    const nextZone = header?.querySelector("[data-building-time-zone]")?.dataset.buildingTimeZone ?? defaultZone;
    if (nextZone !== zone) {
        zone = nextZone;
        let timeZone = zone;
        try { new Intl.DateTimeFormat("vi-VN", { timeZone }); }
        catch (error) { if (!(error instanceof RangeError)) throw error; timeZone = defaultZone; }
        dateFormatter = new Intl.DateTimeFormat("vi-VN", { timeZone, weekday: "long", day: "numeric", month: "long", year: "numeric" });
        hourFormatter = new Intl.DateTimeFormat("vi-VN", { timeZone, hour: "2-digit", minute: "2-digit", hourCycle: "h12" });
    }
    const now = new Date();
    date.textContent = capitalize(dateFormatter.format(now));
    const { time, period: dayPeriod } = formatTimeParts(now);
    clock.textContent = time;
    if (period) period.textContent = dayPeriod;
  }
    function weatherSymbol(code, isDay) {
        if (code === 0) return isDay ? "☀" : "☾";
        if (code <= 3) return "☁";
        if (code <= 48) return "≋";
        if (code <= 67 || code >= 80 && code <= 82) return "☂";
        if (code >= 95) return "⚡";
        return "☁";
    }

    function weatherText(code) {
        if (code === 0) return "Trời quang";
        if (code <= 3) return "Có mây";
        if (code <= 48) return "Sương mù";
        if (code <= 67 || code >= 80 && code <= 82) return "Có mưa";
        if (code >= 95) return "Dông";
        return "Nhiều mây";
    }

    async function updateWeather() {
        weatherRequest?.abort();
        weatherRequest = new AbortController();
        try {
            const url = "https://api.open-meteo.com/v1/forecast?latitude=10.8231&longitude=106.6297&current=temperature_2m,weather_code,is_day&timezone=Asia%2FHo_Chi_Minh";
            const response = await fetch(url, { signal: weatherRequest.signal });
            if (!response.ok) throw new Error(`Weather HTTP ${response.status}`);
            const data = await response.json();
            if (disposed || !Number.isFinite(data.current?.temperature_2m)) return;
            const code = data.current.weather_code;
            temperature.textContent = `${Math.round(data.current.temperature_2m)}°C · ${weatherText(code)}`;
            description.textContent = "TP. Hồ Chí Minh";
            icon.textContent = weatherSymbol(code, data.current.is_day === 1);
        } catch (error) {
            if (disposed || error.name === "AbortError") return;
            temperature.textContent = "Thời tiết chưa có";
            description.textContent = "TP. Hồ Chí Minh";
            icon.textContent = "☁";
        }
    }

    const summary = profile?.querySelector("summary");
    const closeOutside = event => {
        if (profile?.open && !profile.contains(event.target)) profile.open = false;
    };
    const closeOnLink = event => {
        if (event.target.closest("a")) profile.open = false;
    };
    const closeOnEscape = event => {
        if (event.key !== "Escape" || !profile?.open) return;
        profile.open = false;
        summary?.focus();
    };
    document.addEventListener("click", closeOutside);
    profile?.addEventListener("click", closeOnLink);
    profile?.addEventListener("keydown", closeOnEscape);

    updateClock();
    const clockTimer = window.setInterval(updateClock, 15_000);
    let weatherTimer;
    if (icon && temperature && description) {
        updateWeather();
        weatherTimer = window.setInterval(updateWeather, 20 * 60_000);
    }

    return {
        dispose() {
            disposed = true;
            weatherRequest?.abort();
            document.removeEventListener("click", closeOutside);
            profile?.removeEventListener("click", closeOnLink);
            profile?.removeEventListener("keydown", closeOnEscape);
            window.clearInterval(clockTimer);
            window.clearInterval(weatherTimer);
        }
    };
}
