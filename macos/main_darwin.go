package main

import (
	_ "embed"
	"encoding/base64"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"os"
	"path/filepath"
	"runtime"
	"slices"
	"strings"
	"structs"
	"time"

	"github.com/ebitengine/purego"
	"github.com/ebitengine/purego/objc"
)

//go:embed bridge.js
var bridge string

type point struct {
	_    structs.HostLayout
	X, Y float64
}

type size struct {
	_             structs.HostLayout
	Width, Height float64
}

type rect struct {
	_      structs.HostLayout
	Origin point
	Size   size
}

func bounds(x, y, width, height float64) rect {
	return rect{Origin: point{X: x, Y: y}, Size: size{Width: width, Height: height}}
}

func class(name string) objc.ID     { return objc.ID(objc.GetClass(name)) }
func selector(name string) objc.SEL { return objc.RegisterName(name) }
func send(receiver objc.ID, message string, args ...any) objc.ID {
	return receiver.Send(selector(message), args...)
}

func nativeString(value string) objc.ID {
	return send(class("NSString"), "stringWithUTF8String:", value)
}
func text(value objc.ID) string {
	if value == 0 {
		return ""
	}
	return objc.Send[string](value, selector("UTF8String"))
}

type reminder struct {
	TaskID     string `json:"taskId"`
	NoticeID   string `json:"noticeId"`
	Title      string `json:"title"`
	Project    string `json:"project"`
	Label      string `json:"label"`
	PopupShown bool   `json:"popupShown"`
}

type message struct {
	Type     string            `json:"type"`
	Language string            `json:"language"`
	Name     string            `json:"name"`
	Key      string            `json:"key"`
	Value    string            `json:"value"`
	Enabled  bool              `json:"enabled"`
	Items    []reminder        `json:"items"`
	Data     string            `json:"data"`
	ID       string            `json:"id"`
	TaskID   string            `json:"taskId"`
	Files    []attachment      `json:"files"`
	Parts    map[string]string `json:"parts"`
}

type preferences struct {
	Values         map[string]string `json:"values"`
	PopupReminders bool              `json:"popupReminders"`
}

type desktopLabels struct {
	app, open, reminders, quit, reminder, triggered, openReminders string
	snoozeHour, snoozeTomorrow                                     string
	window, closeWindow, minimize, zoom, fullScreen                string
}

var labelsForLanguage = map[string]desktopLabels{
	"en": {"Checklist", "Open Checklist", "Reminders", "Quit Checklist", "Reminder", "Reminders triggered: %d", "Open reminders", "In one hour", "Tomorrow at 09:00",
		"Window", "Close Window", "Minimize", "Zoom", "Toggle Full Screen"},
	"ru": {"Чеклист", "Открыть Чеклист", "Напоминания", "Выйти из Чеклиста", "Напоминание", "Сработало напоминаний: %d", "Открыть напоминания", "Через час", "Завтра в 09:00",
		"Окно", "Закрыть окно", "Свернуть", "Увеличить", "Переключить полноэкранный режим"},
	"fr": {"Checklist", "Ouvrir Checklist", "Rappels", "Quitter Checklist", "Rappel", "Rappels déclenchés : %d", "Ouvrir les rappels", "Dans une heure", "Demain à 09:00",
		"Fenêtre", "Fermer la fenêtre", "Placer dans le Dock", "Agrandir", "Basculer en plein écran"},
	"es": {"Checklist", "Abrir Checklist", "Recordatorios", "Salir de Checklist", "Recordatorio", "Recordatorios activados: %d", "Abrir recordatorios", "En una hora", "Mañana a las 09:00",
		"Ventana", "Cerrar ventana", "Minimizar", "Ampliar", "Alternar pantalla completa"},
	"de": {"Checkliste", "Checkliste öffnen", "Erinnerungen", "Checkliste beenden", "Erinnerung", "Ausgelöste Erinnerungen: %d", "Erinnerungen öffnen", "In einer Stunde", "Morgen um 09:00",
		"Fenster", "Fenster schließen", "Im Dock ablegen", "Zoomen", "Vollbild umschalten"},
}

type host struct {
	app, delegate, window, web                          objc.ID
	tray, trayOpen, trayReminders, trayQuit, appQuit    objc.ID
	windowMenu, closeWindow, minimize, zoom, fullScreen objc.ID
	loginService, popup, popupTimer                     objc.ID
	popupTarget                                         *reminder
	popupNoticeIDs                                      []string
	configPath, indexPath                               string
	backupPath                                          string
	settings                                            preferences
	labels                                              desktopLabels
	language, theme                                     string
	version                                             string
	ready                                               bool
	unread                                              []reminder
	shown                                               map[string]bool
}

func init() { runtime.LockOSThread() }

func main() {
	for _, name := range []string{"Cocoa", "WebKit", "ServiceManagement"} {
		library := "/System/Library/Frameworks/" + name + ".framework/" + name
		if _, err := purego.Dlopen(library, purego.RTLD_LAZY|purego.RTLD_GLOBAL); err != nil {
			fmt.Fprintln(os.Stderr, err)
			return
		}
	}
	pool := send(class("NSAutoreleasePool"), "new")
	defer send(pool, "drain")
	app := send(class("NSApplication"), "sharedApplication")
	send(app, "setActivationPolicy:", int(0))
	h := &host{app: app, theme: "graphite", shown: make(map[string]bool)}
	if err := h.prepare(); err != nil {
		h.showStartupError(err)
		return
	}
	if err := h.registerDelegate(); err != nil {
		h.showStartupError(err)
		return
	}
	send(h.app, "setDelegate:", h.delegate)
	send(h.app, "run")
}

func (h *host) prepare() error {
	executable, err := os.Executable()
	if err != nil {
		return err
	}
	h.indexPath = filepath.Join(filepath.Dir(executable), "..", "Resources", "index.html")
	if _, err := os.Stat(h.indexPath); err != nil {
		return fmt.Errorf("open bundled interface: %w", err)
	}
	config, err := os.UserConfigDir()
	if err != nil {
		return err
	}
	h.configPath = filepath.Join(config, "Checklist", "settings.json")
	h.settings = preferences{Values: make(map[string]string), PopupReminders: true}
	payload, err := os.ReadFile(h.configPath)
	if err == nil {
		if err := json.Unmarshal(payload, &h.settings); err != nil {
			return fmt.Errorf("read saved Checklist data: %w", err)
		}
	} else if !errors.Is(err, os.ErrNotExist) {
		return err
	}
	if h.settings.Values == nil {
		h.settings.Values = make(map[string]string)
	}
	h.language = text(send(send(class("NSLocale"), "preferredLanguages"), "firstObject"))
	h.labels = localizedLabels(h.language)
	return nil
}

func localizedLabels(language string) desktopLabels {
	code, _, _ := strings.Cut(strings.ToLower(language), "-")
	if copy, exists := labelsForLanguage[code]; exists {
		return copy
	}
	return labelsForLanguage["en"]
}

func (h *host) showStartupError(err error) {
	alert := send(class("NSAlert"), "new")
	send(alert, "setMessageText:", nativeString("Checklist could not start"))
	send(alert, "setInformativeText:", nativeString(err.Error()))
	send(h.app, "activateIgnoringOtherApps:", true)
	send(alert, "runModal")
	send(alert, "release")
}

func (h *host) registerDelegate() error {
	method := func(name string, fn any) objc.MethodDef { return objc.MethodDef{Cmd: selector(name), Fn: fn} }
	delegate, err := objc.RegisterClass("ChecklistApplicationDelegate", objc.GetClass("NSObject"), nil, nil, []objc.MethodDef{
		method("applicationDidFinishLaunching:", func(objc.ID, objc.SEL, objc.ID) { h.start() }),
		method("applicationShouldHandleReopen:hasVisibleWindows:", func(objc.ID, objc.SEL, objc.ID, bool) bool {
			h.showWindow()
			return false
		}),
		method("windowShouldClose:", func(objc.ID, objc.SEL, objc.ID) bool {
			send(h.window, "orderOut:", objc.ID(0))
			h.showPendingReminders()
			return false
		}),
		method("windowDidMiniaturize:", func(objc.ID, objc.SEL, objc.ID) { h.showPendingReminders() }),
		method("userContentController:didReceiveScriptMessage:", func(_ objc.ID, _ objc.SEL, _ objc.ID, input objc.ID) {
			h.receive(input)
		}),
		method("checkReminders:", func(objc.ID, objc.SEL, objc.ID) { h.checkReminders() }),
		method("showChecklist:", func(objc.ID, objc.SEL, objc.ID) { h.showWindow() }),
		method("showReminders:", func(objc.ID, objc.SEL, objc.ID) { h.openReminders(nil) }),
		method("openPopup:", func(objc.ID, objc.SEL, objc.ID) { h.openReminders(h.popupTarget) }),
		method("snoozePopupHour:", func(objc.ID, objc.SEL, objc.ID) { h.snoozePopup("hour") }),
		method("snoozePopupTomorrow:", func(objc.ID, objc.SEL, objc.ID) { h.snoozePopup("tomorrow") }),
		method("dismissPopup:", func(objc.ID, objc.SEL, objc.ID) { h.dismissPopup() }),
	})
	if err != nil {
		return err
	}
	h.delegate = send(objc.ID(delegate), "new")
	return nil
}

func (h *host) start() {
	h.loginService = send(class("SMAppService"), "mainAppService")
	bundle := send(class("NSBundle"), "mainBundle")
	h.version = text(send(bundle, "objectForInfoDictionaryKey:", nativeString("CFBundleShortVersionString")))
	h.installMenus()
	configuration := send(class("WKWebViewConfiguration"), "new")
	send(configuration, "setWebsiteDataStore:", send(class("WKWebsiteDataStore"), "nonPersistentDataStore"))
	send(configuration, "setLimitsNavigationsToAppBoundDomains:", true)
	controller := send(configuration, "userContentController")
	values, _ := json.Marshal(h.settings.Values)
	language, _ := json.Marshal(h.language)
	version, _ := json.Marshal(h.version)
	source := strings.TrimSpace(bridge) + "(" + string(values) + "," + string(language) + "," + string(version) + ");"
	script := send(send(class("WKUserScript"), "alloc"), "initWithSource:injectionTime:forMainFrameOnly:", nativeString(source), uint(0), true)
	send(controller, "addUserScript:", script)
	send(script, "release")
	send(controller, "addScriptMessageHandler:name:", h.delegate, nativeString("checklist"))
	h.web = send(send(class("WKWebView"), "alloc"), "initWithFrame:configuration:", bounds(0, 0, 1240, 800), configuration)
	send(configuration, "release")

	const standardStyle = uint(1 | 2 | 4 | 8) // Titled, closable, minimizable, resizable.
	h.window = send(send(class("NSWindow"), "alloc"), "initWithContentRect:styleMask:backing:defer:", bounds(0, 0, 1240, 800), standardStyle, uint(2), false)
	send(h.window, "setReleasedWhenClosed:", false)
	h.fitInitialWindow()
	send(h.window, "setContentView:", h.web)
	send(h.window, "setTitle:", nativeString(h.labels.app))
	send(h.window, "setDelegate:", h.delegate)
	send(h.window, "center")
	url := send(class("NSURL"), "fileURLWithPath:", nativeString(h.indexPath))
	resources := send(class("NSURL"), "fileURLWithPath:isDirectory:", nativeString(filepath.Dir(h.indexPath)), true)
	send(h.web, "loadFileURL:allowingReadAccessToURL:", url, resources)
	send(class("NSTimer"), "scheduledTimerWithTimeInterval:target:selector:userInfo:repeats:", 5.0, h.delegate, selector("checkReminders:"), objc.ID(0), true)
	h.showWindow()
}

func (h *host) fitInitialWindow() {
	const fullScreenPrimary = uint(1 << 7)
	send(h.window, "setCollectionBehavior:", fullScreenPrimary)
	minimum := size{Width: 800, Height: 540}
	screen := send(class("NSScreen"), "mainScreen")
	if screen != 0 {
		visible := objc.Send[rect](screen, selector("visibleFrame"))
		content := objc.Send[rect](h.window, selector("contentRectForFrameRect:"), visible)
		width := max(1, content.Size.Width-24)
		height := max(1, content.Size.Height-24)
		minimum = size{Width: min(minimum.Width, width), Height: min(minimum.Height, height)}
		send(h.window, "setContentSize:", size{Width: min(1240, width), Height: min(800, height)})
	}
	send(h.window, "setContentMinSize:", minimum)
}

func menuItem(menu, target objc.ID, title, action, shortcut string) objc.ID {
	item := send(send(class("NSMenuItem"), "alloc"), "initWithTitle:action:keyEquivalent:", nativeString(title), selector(action), nativeString(shortcut))
	if target != 0 {
		send(item, "setTarget:", target)
	}
	send(menu, "addItem:", item)
	send(item, "release")
	return item
}

func submenu(menu objc.ID, title string) objc.ID {
	item := send(class("NSMenuItem"), "new")
	childMenu := send(send(class("NSMenu"), "alloc"), "initWithTitle:", nativeString(title))
	send(item, "setSubmenu:", childMenu)
	send(menu, "addItem:", item)
	send(item, "release")
	send(childMenu, "release")
	return childMenu
}

func (h *host) installMenus() {
	menu := send(class("NSMenu"), "new")
	appMenu := submenu(menu, h.labels.app)
	h.appQuit = menuItem(appMenu, h.app, h.labels.quit, "terminate:", "q")
	editMenu := submenu(menu, "Edit")
	menuItem(editMenu, 0, "Cut", "cut:", "x")
	menuItem(editMenu, 0, "Copy", "copy:", "c")
	menuItem(editMenu, 0, "Paste", "paste:", "v")
	menuItem(editMenu, 0, "Select All", "selectAll:", "a")
	h.windowMenu = submenu(menu, h.labels.window)
	h.closeWindow = menuItem(h.windowMenu, 0, h.labels.closeWindow, "performClose:", "w")
	h.minimize = menuItem(h.windowMenu, 0, h.labels.minimize, "performMiniaturize:", "m")
	h.zoom = menuItem(h.windowMenu, 0, h.labels.zoom, "performZoom:", "")
	h.fullScreen = menuItem(h.windowMenu, 0, h.labels.fullScreen, "toggleFullScreen:", "f")
	const controlAndCommand = uint((1 << 18) | (1 << 20))
	send(h.fullScreen, "setKeyEquivalentModifierMask:", controlAndCommand)
	send(h.app, "setMainMenu:", menu)
	send(h.app, "setWindowsMenu:", h.windowMenu)
	send(menu, "release")

	bar := send(class("NSStatusBar"), "systemStatusBar")
	h.tray = send(send(bar, "statusItemWithLength:", -1.0), "retain")
	trayMenu := send(class("NSMenu"), "new")
	h.trayOpen = menuItem(trayMenu, h.delegate, h.labels.open, "showChecklist:", "")
	h.trayReminders = menuItem(trayMenu, h.delegate, h.labels.reminders, "showReminders:", "")
	send(trayMenu, "addItem:", send(class("NSMenuItem"), "separatorItem"))
	h.trayQuit = menuItem(trayMenu, h.app, h.labels.quit, "terminate:", "")
	send(h.tray, "setMenu:", trayMenu)
	send(trayMenu, "release")
	h.updateTray()
}

func (h *host) updateTray() {
	label, glyph := h.labels.reminders, "✓"
	if count := len(h.unread); count > 0 {
		label = fmt.Sprintf("%s (%d)", label, count)
		glyph = fmt.Sprintf("✓ %d", count)
	}
	send(h.trayReminders, "setTitle:", nativeString(label))
	button := send(h.tray, "button")
	send(button, "setTitle:", nativeString(glyph))
	send(button, "setToolTip:", nativeString(h.labels.app+" · "+label))
}

func (h *host) setLanguage(language string) {
	h.labels = localizedLabels(language)
	send(h.window, "setTitle:", nativeString(h.labels.app))
	send(h.trayOpen, "setTitle:", nativeString(h.labels.open))
	send(h.trayQuit, "setTitle:", nativeString(h.labels.quit))
	send(h.appQuit, "setTitle:", nativeString(h.labels.quit))
	send(h.windowMenu, "setTitle:", nativeString(h.labels.window))
	send(h.closeWindow, "setTitle:", nativeString(h.labels.closeWindow))
	send(h.minimize, "setTitle:", nativeString(h.labels.minimize))
	send(h.zoom, "setTitle:", nativeString(h.labels.zoom))
	send(h.fullScreen, "setTitle:", nativeString(h.labels.fullScreen))
	h.updateTray()
}

func (h *host) showWindow() {
	h.dismissPopup()
	if objc.Send[bool](h.window, selector("isMiniaturized")) {
		send(h.window, "deminiaturize:", objc.ID(0))
	}
	send(h.window, "makeKeyAndOrderFront:", objc.ID(0))
	send(h.app, "activateIgnoringOtherApps:", true)
	h.checkReminders()
}

func (h *host) checkReminders() {
	if h.ready {
		send(h.web, "evaluateJavaScript:completionHandler:", nativeString("window.checklistDesktop?.checkReminders();"), objc.ID(0))
	}
}

func (h *host) sendMessage(values map[string]any) {
	if !h.ready {
		return
	}
	payload, err := json.Marshal(values)
	if err == nil {
		send(h.web, "evaluateJavaScript:completionHandler:", nativeString("window.checklistMacReceive("+string(payload)+");"), objc.ID(0))
	}
}

func (h *host) openReminders(target *reminder) {
	h.showWindow()
	payload := map[string]any{"type": "openReminder"}
	if target != nil {
		payload["taskId"], payload["noticeId"] = target.TaskID, target.NoticeID
	}
	h.sendMessage(payload)
}

func (h *host) receive(input objc.ID) {
	frame := send(input, "frameInfo")
	url := send(send(frame, "request"), "URL")
	if !objc.Send[bool](frame, selector("isMainFrame")) || !objc.Send[bool](url, selector("isFileURL")) {
		return
	}
	if path := text(send(url, "path")); path != h.indexPath {
		current, currentErr := os.Stat(path)
		expected, expectedErr := os.Stat(h.indexPath)
		if currentErr != nil || expectedErr != nil || !os.SameFile(current, expected) {
			return
		}
	}
	body := send(input, "body")
	data := send(class("NSJSONSerialization"), "dataWithJSONObject:options:error:", body, uint(0), objc.ID(0))
	if data == 0 {
		return
	}
	encoded := send(send(class("NSString"), "alloc"), "initWithData:encoding:", data, uint(4)) // UTF-8.
	var incoming message
	err := json.Unmarshal([]byte(text(encoded)), &incoming)
	send(encoded, "release")
	if err != nil {
		return
	}
	switch incoming.Type {
	case "ready":
		h.ready = true
		h.setLanguage(incoming.Language)
		h.sendSettings("")
	case "getSettings":
		h.sendSettings("")
	case "copyVersion":
		h.copyVersion()
	case "setSetting":
		h.setSetting(incoming.Key, incoming.Enabled)
	case "language":
		h.setLanguage(incoming.Language)
	case "theme":
		h.theme = incoming.Name
	case "reminderState":
		h.updateReminders(incoming.Items)
	case "exportBackup":
		h.exportBackup(incoming.Data, incoming.Files)
	case "readBackup":
		h.readBackup()
	case "exportProjectWorkbook":
		h.exportProjectWorkbook(incoming.Parts)
	case "readProjectWorkbook":
		h.readProjectWorkbook(incoming.ID)
	case "restoreBackup":
		h.restoreBackup(incoming)
	case "addAttachments":
		h.addAttachments(incoming.TaskID)
	case "chooseProjectIcon":
		h.chooseProjectIcon(incoming.ID)
	case "openAttachment":
		if len(incoming.Files) == 1 {
			h.openAttachment(incoming.Files[0])
		}
	case "pruneAttachments":
		h.attachmentStore().prune(incoming.Files)
	case "store":
		h.store(incoming.Key, incoming.Value)
	}
}

func (h *host) copyVersion() {
	if h.version == "" {
		return
	}
	pasteboard := send(class("NSPasteboard"), "generalPasteboard")
	send(pasteboard, "clearContents")
	copied := objc.Send[bool](pasteboard, selector("setString:forType:"), nativeString(h.version), nativeString("public.utf8-plain-text"))
	if copied {
		h.sendMessage(map[string]any{"type": "feedback", "message": "Версия скопирована"})
	} else {
		h.sendMessage(map[string]any{"type": "feedback", "message": "Не удалось скопировать версию.", "error": true})
	}
}

func (h *host) updateReminders(reminders []reminder) {
	for id := range h.shown {
		if !slices.ContainsFunc(reminders, func(item reminder) bool { return item.NoticeID == id }) {
			delete(h.shown, id)
		}
	}
	h.unread = reminders
	h.updateTray()
	h.showPendingReminders()
}

func (h *host) store(key, value string) {
	switch key {
	case "checklist-graphite-prototype-v1", "checklist-ui-preferences":
		h.settings.Values[key] = value
		if err := h.saveSettings(); err != nil {
			h.sendMessage(map[string]any{"type": "storageError"})
		}
	}
}

func (h *host) saveSettings() error {
	directory := filepath.Dir(h.configPath)
	if err := os.MkdirAll(directory, 0700); err != nil {
		return err
	}
	payload, err := json.Marshal(h.settings)
	if err != nil {
		return err
	}
	return writeAtomic(h.configPath, payload)
}

func writeAtomic(path string, data []byte) error {
	file, err := os.CreateTemp(filepath.Dir(path), ".checklist-*")
	if err != nil {
		return err
	}
	defer os.Remove(file.Name())
	_, writeErr := file.Write(data)
	if writeErr == nil {
		writeErr = file.Sync()
	}
	closeErr := file.Close()
	if err := errors.Join(writeErr, closeErr); err != nil {
		return err
	}
	return os.Rename(file.Name(), path)
}

const (
	loginEnabled       = uint(1)
	loginNeedsApproval = uint(2)
)

func (h *host) loginStatus() uint { return objc.Send[uint](h.loginService, selector("status")) }

func (h *host) sendSettings(message string) {
	status := h.loginStatus()
	if message == "" && status == loginNeedsApproval {
		message = "Разрешите запуск в Настройках системы → Основные → Объекты входа."
	}
	h.sendMessage(map[string]any{
		"type": "settings", "startup": status == loginEnabled || status == loginNeedsApproval,
		"popupReminders": h.settings.PopupReminders, "error": message,
	})
}

func (h *host) setSetting(key string, enabled bool) {
	const errorMessage = "Не удалось сохранить настройку macOS."
	switch key {
	case "startup":
		status := h.loginStatus()
		if enabled == (status == loginEnabled || status == loginNeedsApproval) {
			h.sendSettings("")
			return
		}
		action := "unregisterAndReturnError:"
		if enabled {
			action = "registerAndReturnError:"
		}
		if !objc.Send[bool](h.loginService, selector(action), objc.ID(0)) {
			h.sendSettings(errorMessage)
			return
		}
	case "popupReminders":
		previous := h.settings.PopupReminders
		h.settings.PopupReminders = enabled
		if err := h.saveSettings(); err != nil {
			h.settings.PopupReminders = previous
			h.sendSettings(errorMessage)
			return
		}
		if !enabled {
			h.dismissPopup()
		} else {
			h.showPendingReminders()
		}
	}
	h.sendSettings("")
}

func (h *host) attachmentStore() attachmentStore {
	return attachmentStore(filepath.Join(filepath.Dir(h.configPath), "attachments"))
}

func (h *host) exportBackup(data string, files []attachment) {
	if !json.Valid([]byte(data)) {
		return
	}
	panel := send(class("NSSavePanel"), "savePanel")
	send(panel, "setAllowedFileTypes:", send(class("NSArray"), "arrayWithObject:", nativeString("zip")))
	send(panel, "setAllowsOtherFileTypes:", false)
	send(panel, "setNameFieldStringValue:", nativeString("checklist-"+time.Now().Format("2006-01-02")+".zip"))
	if objc.Send[int](panel, selector("runModal")) != 1 {
		return
	}
	path := text(send(send(panel, "URL"), "path"))
	if err := h.attachmentStore().export(path, data, files); err != nil {
		h.sendMessage(map[string]any{"type": "feedback", "message": "Не удалось сохранить копию", "error": true})
		return
	}
	h.sendMessage(map[string]any{"type": "feedback", "message": "Копия сохранена"})
}

func openFiles(multiple bool, types ...string) []string {
	panel := send(class("NSOpenPanel"), "openPanel")
	send(panel, "setCanChooseFiles:", true)
	send(panel, "setCanChooseDirectories:", false)
	send(panel, "setAllowsMultipleSelection:", multiple)
	if len(types) > 0 {
		allowed := send(class("NSMutableArray"), "array")
		for _, kind := range types {
			send(allowed, "addObject:", nativeString(kind))
		}
		send(panel, "setAllowedFileTypes:", allowed)
	}
	if objc.Send[int](panel, selector("runModal")) != 1 {
		return nil
	}
	urls := send(panel, "URLs")
	count := objc.Send[uint](urls, selector("count"))
	paths := make([]string, 0, count)
	for i := uint(0); i < count; i++ {
		url := send(urls, "objectAtIndex:", i)
		paths = append(paths, text(send(url, "path")))
	}
	return paths
}

func (h *host) chooseProjectIcon(id string) {
	const limit = 10 * 1024 * 1024
	result := map[string]any{"type": "projectIcon", "id": id}
	defer h.sendMessage(result)

	paths := openFiles(false, "png", "jpg", "jpeg", "webp", "gif", "ico")
	if len(paths) == 0 {
		return
	}
	file, err := os.Open(paths[0])
	if err != nil {
		result["error"] = "Не удалось открыть картинку. Попробуй другой файл."
		return
	}
	defer file.Close()
	data, err := io.ReadAll(io.LimitReader(file, limit+1))
	if err != nil || len(data) == 0 {
		result["error"] = "Не удалось открыть картинку. Попробуй другой файл."
	} else if len(data) > limit {
		result["error"] = "Выбери картинку до 10 МБ."
	} else {
		result["data"] = base64.StdEncoding.EncodeToString(data)
	}
}

func (h *host) addAttachments(task string) {
	if task == "" {
		return
	}
	paths := openFiles(true)
	if len(paths) == 0 {
		return
	}
	files, err := h.attachmentStore().add(paths)
	if err != nil {
		h.sendMessage(map[string]any{"type": "attachmentError", "message": "Не удалось прикрепить файлы."})
		return
	}
	h.sendMessage(map[string]any{"type": "attachmentsAdded", "taskId": task, "files": files})
}

func (h *host) openAttachment(file attachment) {
	path, err := h.attachmentStore().filePath(file)
	if err == nil {
		if _, err = os.Stat(path); err == nil {
			original := strings.ToLower(filepath.Ext(path))
			if slices.Contains([]string{".command", ".terminal", ".workflow", ".sh", ".webloc"}, original) {
				path = filepath.Dir(path)
			}
			url := send(class("NSURL"), "fileURLWithPath:", nativeString(path))
			workspace := send(class("NSWorkspace"), "sharedWorkspace")
			if objc.Send[bool](workspace, selector("openURL:"), url) {
				return
			}
		}
	}
	h.sendMessage(map[string]any{"type": "attachmentError", "message": "Не удалось открыть файл."})
}

func (h *host) exportProjectWorkbook(parts map[string]string) {
	result := map[string]any{"type": "projectWorkbookExport", "result": "error"}
	defer h.sendMessage(result)
	payload, err := zipProjectWorkbook(parts)
	if err != nil {
		return
	}
	panel := send(class("NSSavePanel"), "savePanel")
	send(panel, "setAllowedFileTypes:", send(class("NSArray"), "arrayWithObject:", nativeString("xlsx")))
	send(panel, "setAllowsOtherFileTypes:", false)
	send(panel, "setNameFieldStringValue:", nativeString("Checklist-Tasks-"+time.Now().Format("2006-01-02")+".xlsx"))
	if objc.Send[int](panel, selector("runModal")) != 1 {
		result["result"] = "canceled"
		return
	}
	path := text(send(send(panel, "URL"), "path"))
	if writeAtomic(path, payload) == nil {
		result["result"] = "saved"
	}
}

func (h *host) readProjectWorkbook(id string) {
	if id == "" {
		return
	}
	result := map[string]any{"type": "projectWorkbookRead", "id": id}
	defer h.sendMessage(result)
	paths := openFiles(false, "xlsx")
	if len(paths) == 0 {
		result["result"] = "canceled"
		return
	}
	parts, err := readProjectWorkbook(paths[0])
	if err != nil {
		result["result"] = "error"
		return
	}
	result["parts"] = parts
}

func (h *host) readBackup() {
	h.backupPath = ""
	paths := openFiles(false, "zip", "json")
	if len(paths) == 0 {
		return
	}
	path := paths[0]
	archive := strings.EqualFold(filepath.Ext(path), ".zip")
	data, err := readBackup(path, archive)
	if err != nil {
		h.sendMessage(map[string]any{"type": "feedback", "message": "Не удалось прочитать резервную копию Чеклиста.", "error": true})
		return
	}
	if archive {
		h.backupPath = path
	}
	h.sendMessage(map[string]any{"type": "backupRead", "data": data, "archive": archive})
}

func (h *host) restoreBackup(incoming message) {
	result := map[string]any{"type": "backupFilesReady", "id": incoming.ID}
	if !json.Valid([]byte(incoming.Data)) || h.attachmentStore().restore(h.backupPath, incoming.Files) != nil {
		result["error"] = true
		h.sendMessage(result)
		return
	}
	const key = "checklist-graphite-prototype-v1"
	previous, existed := h.settings.Values[key]
	h.settings.Values[key] = incoming.Data
	if err := h.saveSettings(); err != nil {
		if existed {
			h.settings.Values[key] = previous
		} else {
			delete(h.settings.Values, key)
		}
		for _, file := range incoming.Files {
			h.attachmentStore().remove(file.NewID)
		}
		result["error"] = true
	} else {
		result["data"] = incoming.Data
	}
	h.sendMessage(result)
}
