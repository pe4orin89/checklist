package main

import (
	"fmt"
	"strings"

	"github.com/ebitengine/purego/objc"
)

type popupPalette struct {
	surface, border, text, muted, accent uint32
}

var popupColors = map[string]popupPalette{
	"graphite": {0x252628, 0x45484a, 0xf0f1f0, 0xabadaf, 0xa7ddbe},
	"light":    {0xf9fbfa, 0xb4c3b8, 0x19251e, 0x47574e, 0x236641},
	"blue":     {0x20314a, 0x506785, 0xeef5ff, 0xb7c8df, 0xa9cbff},
}

func color(rgb uint32) objc.ID {
	channel := func(shift uint32) float64 { return float64((rgb>>shift)&0xff) / 255 }
	return send(class("NSColor"), "colorWithSRGBRed:green:blue:alpha:", channel(16), channel(8), channel(0), 1.0)
}

func addPopupLabel(view objc.ID, message string, frame rect, size float64, bold bool, rgb uint32) {
	label := send(class("NSTextField"), "labelWithString:", nativeString(message))
	fontSelector := "systemFontOfSize:"
	if bold {
		fontSelector = "boldSystemFontOfSize:"
	}
	send(label, "setFont:", send(class("NSFont"), fontSelector, size))
	send(label, "setTextColor:", color(rgb))
	send(label, "setLineBreakMode:", uint(4)) // Truncate the tail.
	send(label, "setFrame:", frame)
	send(view, "addSubview:", label)
}

func (h *host) popupButton(view objc.ID, title, action string, frame rect) objc.ID {
	button := send(class("NSButton"), "buttonWithTitle:target:action:", nativeString(title), h.delegate, selector(action))
	send(button, "setBordered:", false)
	send(button, "setFrame:", frame)
	send(view, "addSubview:", button)
	return button
}

func (h *host) showPendingReminders() {
	if !h.ready || !h.settings.PopupReminders {
		return
	}
	if objc.Send[bool](h.window, selector("isVisible")) && !objc.Send[bool](h.window, selector("isMiniaturized")) {
		return
	}
	var pending []reminder
	for _, item := range h.unread {
		if !item.PopupShown && !h.shown[item.NoticeID] {
			pending = append(pending, item)
		}
	}
	if len(pending) == 0 {
		return
	}
	var target *reminder
	title, subtitle := fmt.Sprintf(h.labels.triggered, len(pending)), h.labels.openReminders
	if len(pending) == 1 {
		target = &pending[0]
		title = target.Title
		subtitle = target.Project
		if target.Label != "" {
			subtitle = strings.TrimPrefix(subtitle+" · "+target.Label, " · ")
		}
	}
	ids := make([]string, 0, len(pending))
	for _, item := range pending {
		ids = append(ids, item.NoticeID)
	}
	if !h.showPopup(title, subtitle, target, ids) {
		return
	}
	for _, id := range ids {
		h.shown[id] = true
	}
	h.sendMessage(map[string]any{"type": "reminderPopupsShown", "ids": ids})
}

func (h *host) showPopup(title, subtitle string, target *reminder, ids []string) bool {
	const width, height = 348.0, 138.0
	screen := send(class("NSScreen"), "mainScreen")
	if screen == 0 {
		return false
	}
	visible := objc.Send[rect](screen, selector("visibleFrame"))
	frame := bounds(visible.Origin.X+visible.Size.Width-width-12, visible.Origin.Y+visible.Size.Height-height-12, width, height)
	h.dismissPopup()
	const nonactivatingPanel = uint(1 << 7)
	h.popup = send(send(class("NSPanel"), "alloc"), "initWithContentRect:styleMask:backing:defer:", frame, nonactivatingPanel, uint(2), false)
	if h.popup == 0 {
		return false
	}
	h.popupTarget = target
	h.popupNoticeIDs = ids
	send(h.popup, "setReleasedWhenClosed:", false)
	send(h.popup, "setFloatingPanel:", true)
	send(h.popup, "setHidesOnDeactivate:", false)
	send(h.popup, "setLevel:", int(25))
	send(h.popup, "setCollectionBehavior:", uint(1|(1<<8))) // All spaces and full-screen auxiliary.
	send(h.popup, "setOpaque:", false)
	send(h.popup, "setBackgroundColor:", send(class("NSColor"), "clearColor"))
	send(h.popup, "setHasShadow:", true)
	palette, found := popupColors[h.theme]
	if !found {
		palette = popupColors["graphite"]
	}
	view := send(send(class("NSView"), "alloc"), "initWithFrame:", bounds(0, 0, width, height))
	send(view, "setWantsLayer:", true)
	layer := send(view, "layer")
	send(layer, "setBackgroundColor:", send(color(palette.surface), "CGColor"))
	send(layer, "setBorderColor:", send(color(palette.border), "CGColor"))
	send(layer, "setBorderWidth:", 1.0)
	send(layer, "setCornerRadius:", 11.0)
	addPopupLabel(view, h.labels.reminder, bounds(15, 108, 292, 18), 12, true, palette.accent)
	addPopupLabel(view, title, bounds(15, 77, 316, 22), 15, true, palette.text)
	addPopupLabel(view, subtitle, bounds(15, 47, 316, 19), 12, false, palette.muted)
	openButton := h.popupButton(view, "", "openPopup:", bounds(0, 0, width, height))
	send(openButton, "setAccessibilityLabel:", nativeString(title))
	closeButton := h.popupButton(view, "×", "dismissPopup:", bounds(310, 104, 28, 26))
	send(closeButton, "setContentTintColor:", color(palette.muted))
	hour := h.popupButton(view, h.labels.snoozeHour, "snoozePopupHour:", bounds(80, 10, 110, 28))
	tomorrow := h.popupButton(view, h.labels.snoozeTomorrow, "snoozePopupTomorrow:", bounds(194, 10, 140, 28))
	send(hour, "setContentTintColor:", color(palette.accent))
	send(tomorrow, "setContentTintColor:", color(palette.accent))
	send(h.popup, "setContentView:", view)
	send(view, "release")
	send(h.popup, "orderFrontRegardless")
	h.popupTimer = send(class("NSTimer"), "scheduledTimerWithTimeInterval:target:selector:userInfo:repeats:", 7.5, h.delegate, selector("dismissPopup:"), objc.ID(0), false)
	return true
}

func (h *host) snoozePopup(delay string) {
	ids := h.popupNoticeIDs
	if len(ids) == 0 {
		return
	}
	h.dismissPopup()
	h.sendMessage(map[string]any{"type": "snoozeReminders", "ids": ids, "delay": delay})
}

func (h *host) dismissPopup() {
	if h.popupTimer != 0 {
		send(h.popupTimer, "invalidate")
		h.popupTimer = 0
	}
	if h.popup != 0 {
		panel := h.popup
		h.popup = 0
		send(panel, "orderOut:", objc.ID(0))
		send(panel, "close")
		send(panel, "release")
	}
	h.popupTarget = nil
	h.popupNoticeIDs = nil
}
