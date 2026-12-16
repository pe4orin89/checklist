"use strict";

window.checklistProjectWorkbook = (() => {
  const spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
  const office = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
  const relationships = "http://schemas.openxmlformats.org/package/2006/relationships";
  const xml = '<?xml version="1.0" encoding="UTF-8"?>';
  const day = 86400000;
  const epoch1900 = Date.UTC(1899, 11, 31);
  const epoch1904 = Date.UTC(1904, 0, 1);
  const march1900 = Date.UTC(1900, 2, 1);

  function encodeText(value) {
    return String(value).replace(/_(?=x[\da-f]{4}_)/gi, "_x005F_")
      .replace(/[\u0000-\u0008\u000B-\u000D\u000E-\u001F\uD800-\uDFFF\uFFFE\uFFFF]/gu,
        character => "_x" + character.charCodeAt(0).toString(16).padStart(4, "0") + "_")
      .replace(/[&<>]/g, character => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;" })[character]);
  }

  function decodeText(value) {
    return value.replace(/_x([\da-f]{4})_/gi, (_, code) => String.fromCharCode(parseInt(code, 16)));
  }

  function dateSerial(value) {
    const match = value.match(/^(\d{4}-\d{2}-\d{2})(?:T(\d{2}:\d{2}))?$/);
    if (!match) return null;
    const [, date, time] = match;
    const instant = Date.parse(date + "T" + (time ?? "00:00") + "Z");
    if (!Number.isFinite(instant) || instant <= epoch1900) return null;
    return { serial: (instant - epoch1900) / day + Number(instant >= march1900), timed: Boolean(time) };
  }

  function cell(reference, value, kind, header) {
    if (value === "" || value == null) return "";
    const date = !header && kind === "date" ? dateSerial(value) : null;
    if (date) return `<c r="${reference}" s="${date.timed ? 4 : 3}"><v>${date.serial}</v></c>`;
    if (kind === "number" && Number.isSafeInteger(value)) return `<c r="${reference}"><v>${value}</v></c>`;
    const style = header ? 1 : kind === "wrapped" ? 2 : 0;
    return `<c r="${reference}" t="inlineStr" s="${style}"><is><t xml:space="preserve">${encodeText(value)}</t></is></c>`;
  }

  function styles() {
    return xml + `<styleSheet xmlns="${spreadsheet}">
      <numFmts count="2"><numFmt numFmtId="164" formatCode="yyyy-mm-dd"/><numFmt numFmtId="165" formatCode="yyyy-mm-dd hh:mm"/></numFmts>
      <fonts count="2"><font><sz val="10"/><name val="Helvetica Neue"/></font>
        <font><b/><sz val="10"/><color rgb="FFFFFFFF"/><name val="Helvetica Neue"/></font></fonts>
      <fills count="3"><fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
        <fill><patternFill patternType="solid"><fgColor rgb="FF25394C"/><bgColor indexed="64"/></patternFill></fill></fills>
      <borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>
      <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
      <cellXfs count="5">
        <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
        <xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>
        <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
        <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        <xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
      </cellXfs>
      <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
    </styleSheet>`;
  }

  function write(columns, tasks) {
    function row(number, cells) {
      return `<row r="${number}">${columns.map((column, index) => cell(
        String.fromCharCode(65 + index) + number, cells[column.key], column.kind, number === 1)).join("")}</row>`;
    }
    const headings = Object.fromEntries(columns.map(column => [column.key, column.label]));
    const widths = columns.map(({ width }, index) =>
      `<col min="${index + 1}" max="${index + 1}" width="${width}" customWidth="1"/>`).join("");
    const filter = tasks.length ? `<autoFilter ref="A1:${String.fromCharCode(64 + columns.length)}${tasks.length + 1}"/>` : "";
    return {
      "[Content_Types].xml": xml + `<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
        <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
        <Default Extension="xml" ContentType="application/xml"/>
        <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
        <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
        <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
      </Types>`,
      "_rels/.rels": xml + `<Relationships xmlns="${relationships}">
        <Relationship Id="rId1" Type="${office}/officeDocument" Target="xl/workbook.xml"/>
      </Relationships>`,
      "xl/workbook.xml": xml + `<workbook xmlns="${spreadsheet}" xmlns:r="${office}">
        <bookViews><workbookView/></bookViews>
        <sheets><sheet name="Tasks" sheetId="1" r:id="rId1"/></sheets>
      </workbook>`,
      "xl/_rels/workbook.xml.rels": xml + `<Relationships xmlns="${relationships}">
        <Relationship Id="rId1" Type="${office}/worksheet" Target="worksheets/sheet1.xml"/>
        <Relationship Id="rId2" Type="${office}/styles" Target="styles.xml"/>
      </Relationships>`,
      "xl/styles.xml": styles(),
      "xl/worksheets/sheet1.xml": xml + `<worksheet xmlns="${spreadsheet}">
        <sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>
        <cols>${widths}</cols><sheetData>${row(1, headings)}${tasks.map((task, index) => row(index + 2, task)).join("")}</sheetData>${filter}
      </worksheet>`
    };
  }

  function parse(source, root) {
    if (typeof source !== "string" || /<!DOCTYPE/i.test(source)) throw new Error("Invalid workbook part");
    const doc = new DOMParser().parseFromString(source, "application/xml");
    if (doc.documentElement.localName !== root || doc.querySelector("parsererror")) {
      throw new Error("Invalid workbook XML");
    }
    return doc.documentElement;
  }

  function elements(root, tag) {
    return [...root.getElementsByTagNameNS("*", tag)];
  }

  function partPath(target) {
    const url = new URL(target, "https://checklist.local/xl/workbook.xml");
    return url.origin === "https://checklist.local" ? url.pathname.slice(1) : "";
  }

  function textOf(element) {
    return decodeText(elements(element, "t").filter(text => text.parentElement?.localName !== "rPh")
      .map(text => text.textContent).join(""));
  }

  function timeStyles(source) {
    if (!source) return [];
    const root = parse(source, "styleSheet");
    const codes = new Map(elements(root, "numFmt").map(format =>
      [Number(format.getAttribute("numFmtId")), format.getAttribute("formatCode")]));
    const formats = elements(root, "cellXfs")[0];
    return [...(formats?.children ?? [])].map(format => {
      const id = Number(format.getAttribute("numFmtId"));
      const custom = (codes.get(id) ?? "").replace(/"[^"]*"|\\.|_(.)|\*(.)|\[[^\]]+\]/g, "");
      return [18, 19, 20, 21, 22, 45, 46, 47].includes(id) || /[hs]/i.test(custom);
    });
  }

  function serialDate(value, date1904, timed) {
    const serial = Number(value);
    if (!Number.isFinite(serial) || serial < 0 || (!date1904 && Math.floor(serial) === 60)) return value;
    const epoch = date1904 ? epoch1904 : epoch1900 - (serial >= 61 ? day : 0);
    const minute = Math.round(serial * 1440);
    const instant = new Date(epoch + minute * 60000);
    if (!Number.isFinite(instant.getTime())) return value;
    return instant.toISOString().slice(0, timed || minute % 1440 ? 16 : 10);
  }

  function readCell(cell, shared, withTime, date1904, kind) {
    const type = cell.getAttribute("t");
    if (type === "inlineStr") return textOf(cell);
    const value = elements(cell, "v")[0]?.textContent ?? "";
    if (type === "s") return value ? (shared[Number(value)] ?? "") : "";
    if (kind === "date" && value && (!type || type === "n")) {
      return serialDate(value, date1904, withTime[Number(cell.getAttribute("s"))]);
    }
    return type === "str" ? decodeText(value) : value;
  }

  function columnIndex(cell) {
    return cell.getAttribute("r")?.match(/^[A-Z]+/i)?.[0].toUpperCase();
  }

  function read(parts, columns) {
    const book = parse(parts["xl/workbook.xml"], "workbook");
    const links = elements(parse(parts["xl/_rels/workbook.xml.rels"], "Relationships"), "Relationship")
      .filter(link => link.getAttribute("TargetMode") !== "External");
    const linkPath = type => {
      const link = links.find(element => element.getAttribute("Type")?.endsWith("/" + type));
      return link ? partPath(link.getAttribute("Target")) : "";
    };
    const indexed = new Map(links.map(link => [link.getAttribute("Id"), partPath(link.getAttribute("Target"))]));
    const stringSource = parts[linkPath("sharedStrings") || "xl/sharedStrings.xml"];
    const shared = stringSource ? elements(parse(stringSource, "sst"), "si").map(textOf) : [];
    const withTime = timeStyles(parts[linkPath("styles") || "xl/styles.xml"]);
    const date1904 = ["1", "true"].includes(elements(book, "workbookPr")[0]?.getAttribute("date1904"));
    const normalized = value => value.trim().toLowerCase();
    const matches = new Map(columns.flatMap(column => [column.label, ...column.aliases].map(label => [normalized(label), column])));
    for (const sheet of elements(book, "sheet")) {
      const id = sheet.getAttributeNS(office, "id") || sheet.getAttribute("r:id");
      const source = parts[indexed.get(id)];
      if (!source) continue;
      const rows = elements(parse(source, "worksheet"), "row");
      const cellValue = (cell, kind) => readCell(cell, shared, withTime, date1904, kind);
      const headerIndex = rows.findIndex(row => elements(row, "c").some(cell => cellValue(cell).trim()));
      if (headerIndex < 0) continue;
      const mapping = new Map();
      const keys = new Set();
      for (const cell of elements(rows[headerIndex], "c")) {
        const column = matches.get(normalized(cellValue(cell)));
        const address = columnIndex(cell);
        if (!column || !address) continue;
        if (keys.has(column.key)) throw new Error("Duplicate workbook column");
        keys.add(column.key);
        mapping.set(address, column);
      }
      if (!keys.has("title")) continue;
      const tasks = [];
      for (let index = headerIndex + 1; index < rows.length; index++) {
        const row = rows[index];
        const values = {};
        for (const cell of elements(row, "c")) {
          const column = mapping.get(columnIndex(cell));
          if (column) values[column.key] = cellValue(cell, column.kind);
        }
        if (Object.values(values).some(value => value.trim())) {
          tasks.push({ line: Number(row.getAttribute("r")) || index + 1, ...values });
        }
      }
      return tasks;
    }
    return null;
  }

  return { write, read };
})();
