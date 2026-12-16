package main

import (
	"archive/zip"
	"bytes"
	"errors"
	"io"
	"strings"
)

const maxWorkbookXMLBytes = 32 * 1024 * 1024

var workbookExportParts = []string{
	"[Content_Types].xml", "_rels/.rels", "xl/workbook.xml",
	"xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml",
}

func workbookPart(name string) bool {
	switch name {
	case "xl/workbook.xml", "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/sharedStrings.xml":
		return true
	}
	return strings.HasPrefix(name, "xl/worksheets/") && strings.HasSuffix(name, ".xml")
}

func readProjectWorkbook(path string) (map[string]string, error) {
	archive, err := zip.OpenReader(path)
	if err != nil {
		return nil, err
	}
	defer archive.Close()
	parts := make(map[string]string)
	remaining := maxWorkbookXMLBytes
	for _, entry := range archive.File {
		if !workbookPart(entry.Name) {
			continue
		}
		if _, exists := parts[entry.Name]; exists || entry.UncompressedSize64 > uint64(remaining) {
			return nil, errors.New("invalid workbook archive")
		}
		reader, err := entry.Open()
		if err != nil {
			return nil, err
		}
		data, err := io.ReadAll(io.LimitReader(reader, int64(entry.UncompressedSize64)+1))
		closeErr := reader.Close()
		if err != nil || closeErr != nil || uint64(len(data)) != entry.UncompressedSize64 {
			return nil, errors.New("invalid workbook entry")
		}
		parts[entry.Name] = strings.TrimPrefix(string(data), "\uFEFF")
		remaining -= len(data)
	}
	return parts, nil
}

func zipProjectWorkbook(parts map[string]string) ([]byte, error) {
	if len(parts) != len(workbookExportParts) {
		return nil, errors.New("invalid workbook layout")
	}
	size := 0
	for _, name := range workbookExportParts {
		if parts[name] == "" {
			return nil, errors.New("missing workbook part")
		}
		size += len(parts[name])
		if size > maxWorkbookXMLBytes {
			return nil, errors.New("workbook exceeds the size limit")
		}
	}
	var buffer bytes.Buffer
	archive := zip.NewWriter(&buffer)
	for _, name := range workbookExportParts {
		writer, err := archive.Create(name)
		if err != nil {
			return nil, err
		}
		if _, err := io.WriteString(writer, parts[name]); err != nil {
			return nil, err
		}
	}
	if err := archive.Close(); err != nil {
		return nil, err
	}
	return buffer.Bytes(), nil
}
