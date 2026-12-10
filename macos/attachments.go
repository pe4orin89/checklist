package main

import (
	"archive/zip"
	"crypto/rand"
	"encoding/hex"
	"errors"
	"io"
	"os"
	"path/filepath"
	"regexp"
)

const maxBackupDataBytes = 64 * 1024 * 1024

var assetID = regexp.MustCompile(`^[0-9a-f]{32}$`)
var fileExtension = regexp.MustCompile(`^\.[A-Za-z0-9]{1,12}$`)

type attachment struct {
	ID    string `json:"id"`
	Name  string `json:"name"`
	NewID string `json:"newId,omitempty"`
}

type attachmentStore string

func (store attachmentStore) filePath(file attachment) (string, error) {
	if !assetID.MatchString(file.ID) || file.Name == "" {
		return "", errors.New("invalid attachment")
	}
	extension := filepath.Ext(file.Name)
	if !fileExtension.MatchString(extension) {
		extension = ""
	}
	return filepath.Join(string(store), file.ID, "file"+extension), nil
}

func (store attachmentStore) add(paths []string) ([]attachment, error) {
	added := make([]attachment, 0, len(paths))
	for _, path := range paths {
		var randomID [16]byte
		if _, err := rand.Read(randomID[:]); err != nil {
			return nil, err
		}
		file := attachment{ID: hex.EncodeToString(randomID[:]), Name: filepath.Base(path)}
		source, err := os.Open(path)
		if err == nil {
			err = store.copy(file, source)
			source.Close()
		}
		if err != nil {
			for _, item := range added {
				store.remove(item.ID)
			}
			return nil, err
		}
		added = append(added, file)
	}
	return added, nil
}

func (store attachmentStore) copy(file attachment, source io.Reader) error {
	path, err := store.filePath(file)
	if err != nil {
		return err
	}
	if err := os.MkdirAll(string(store), 0700); err != nil {
		return err
	}
	if err := os.Mkdir(filepath.Dir(path), 0700); err != nil {
		return err
	}
	destination, err := os.OpenFile(path, os.O_WRONLY|os.O_CREATE|os.O_EXCL, 0600)
	if err == nil {
		_, writeErr := io.Copy(destination, source)
		err = errors.Join(writeErr, destination.Close())
	}
	if err != nil {
		store.remove(file.ID)
	}
	return err
}

func (store attachmentStore) remove(id string) {
	if !assetID.MatchString(id) {
		return
	}
	path := filepath.Join(string(store), id)
	info, err := os.Lstat(path)
	if err != nil || !info.IsDir() {
		return
	}
	files, err := os.ReadDir(path)
	if err != nil {
		return
	}
	for _, file := range files {
		if !file.IsDir() {
			os.Remove(filepath.Join(path, file.Name()))
		}
	}
	os.Remove(path)
}

func (store attachmentStore) prune(files []attachment) {
	keep := make(map[string]bool, len(files))
	for _, file := range files {
		keep[file.ID] = true
	}
	entries, _ := os.ReadDir(string(store))
	for _, entry := range entries {
		if entry.IsDir() && !keep[entry.Name()] {
			store.remove(entry.Name())
		}
	}
}

func (store attachmentStore) export(path, data string, files []attachment) error {
	if len(data) > maxBackupDataBytes {
		return errors.New("backup data exceeds size limit")
	}
	temporary, err := os.CreateTemp(filepath.Dir(path), ".checklist-*")
	if err != nil {
		return err
	}
	defer os.Remove(temporary.Name())
	archive := zip.NewWriter(temporary)
	writeErr := store.writeBackup(archive, data, files)
	archiveErr := archive.Close()
	fileErr := temporary.Close()
	if err := errors.Join(writeErr, archiveErr, fileErr); err != nil {
		return err
	}
	return os.Rename(temporary.Name(), path)
}

func (store attachmentStore) writeBackup(archive *zip.Writer, data string, files []attachment) error {
	manifest, err := archive.Create("data.json")
	if err != nil {
		return err
	}
	if _, err = io.WriteString(manifest, data); err != nil {
		return err
	}
	for _, file := range files {
		path, err := store.filePath(file)
		if err != nil {
			return err
		}
		entry, err := archive.Create("files/" + file.ID)
		if err != nil {
			return err
		}
		source, err := os.Open(path)
		if err != nil {
			return err
		}
		_, err = io.Copy(entry, source)
		source.Close()
		if err != nil {
			return err
		}
	}
	return nil
}

func readBackup(path string, zipped bool) (string, error) {
	if !zipped {
		file, err := os.Open(path)
		if err != nil {
			return "", err
		}
		defer file.Close()
		return readBackupData(file)
	}
	archive, err := zip.OpenReader(path)
	if err != nil {
		return "", err
	}
	defer archive.Close()
	entries := backupEntries(archive.File)
	entry := entries["data.json"]
	if entry == nil || entry.FileInfo().IsDir() {
		return "", errors.New("missing backup data")
	}
	file, err := entry.Open()
	if err != nil {
		return "", err
	}
	defer file.Close()
	return readBackupData(file)
}

func readBackupData(file io.Reader) (string, error) {
	data, err := io.ReadAll(io.LimitReader(file, maxBackupDataBytes+1))
	if len(data) > maxBackupDataBytes {
		return "", errors.New("backup data exceeds size limit")
	}
	return string(data), err
}

func backupEntries(files []*zip.File) map[string]*zip.File {
	entries := make(map[string]*zip.File, len(files))
	for _, file := range files {
		if _, exists := entries[file.Name]; exists {
			entries[file.Name] = nil
		} else {
			entries[file.Name] = file
		}
	}
	return entries
}

func (store attachmentStore) restore(path string, files []attachment) (err error) {
	if len(files) == 0 {
		return nil
	}
	archive, err := zip.OpenReader(path)
	if err != nil {
		return err
	}
	defer archive.Close()
	entries := backupEntries(archive.File)
	var copied []string
	defer func() {
		if err != nil {
			for _, id := range copied {
				store.remove(id)
			}
		}
	}()
	for _, file := range files {
		entry := entries["files/"+file.ID]
		if !assetID.MatchString(file.ID) || entry == nil || entry.FileInfo().IsDir() {
			return errors.New("missing attachment in backup")
		}
		source, err := entry.Open()
		if err != nil {
			return err
		}
		copyErr := store.copy(attachment{ID: file.NewID, Name: file.Name}, source)
		source.Close()
		if copyErr != nil {
			return copyErr
		}
		copied = append(copied, file.NewID)
	}
	return nil
}
