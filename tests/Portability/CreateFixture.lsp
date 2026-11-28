; Runs only in the disposable Core Console drawing created by Test-DwgPortability.ps1.
(defun hw:require (condition message)
  (if (not condition)
    (progn (princ (strcat "\n[FAIL] " message "\n")) (exit))))

(defun hw:insert-test-block (name x /)
  (hw:require
    (entmake (list '(0 . "BLOCK") (cons 2 name) '(70 . 0) '(10 0.0 0.0 0.0)))
    "Cannot create test block")
  (hw:require
    (entmake '((0 . "LWPOLYLINE") (100 . "AcDbEntity") (100 . "AcDbPolyline")
               (90 . 4) (70 . 1) (10 0.0 0.0) (10 10.0 0.0)
               (10 10.0 10.0) (10 0.0 10.0)))
    "Cannot create test boundary")
  (entmake '((0 . "ENDBLK")))
  (hw:require
    (entmake (list '(0 . "INSERT") (cons 2 name) (list 10 x 0.0 0.0)))
    "Cannot insert test block")
  (entlast))

(defun hw:create-fixture (output / hatch-ref wipeout-ref circle)
  (hw:require (and (getcname "TH") (getcname "TW") (getcname "O2W"))
              "Plugin commands were not loaded")
  (setq hatch-ref (hw:insert-test-block "HW_PORT_HATCH" 0.0))
  (command "TH" hatch-ref "")
  (setq wipeout-ref (hw:insert-test-block "HW_PORT_WIPEOUT" 20.0))
  (command "TW" wipeout-ref "")
  (command "_.CIRCLE" '(45.0 5.0 0.0) 5.0)
  (setq circle (entlast))
  (command "O2W" circle "" "")
  ; A line crossing the masks also exercises native draw-order persistence.
  (entmake '((0 . "LINE") (10 -5.0 5.0 0.0) (11 55.0 5.0 0.0)))
  (command "_.REGEN")
  (command "_.SAVEAS" "2018" output)
  (hw:require (findfile output) "Fixture DWG was not saved")
  (princ "\nHATCHWIPEOUT_PORTABILITY_CREATED\n")
  (princ))
