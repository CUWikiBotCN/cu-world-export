from cuwe_reader.cli import main


def test_validate_ok(export_zip, capsys):
    assert main(["validate", str(export_zip)]) == 0
    assert capsys.readouterr().out.rstrip().endswith("OK")


def test_validate_problems(export_dir, capsys):
    (export_dir / "world.json").write_text("{}")
    assert main(["validate", str(export_dir)]) == 1
    assert "FAILED" in capsys.readouterr().out


def test_validate_missing_path(tmp_path, capsys):
    assert main(["validate", str(tmp_path / "missing.cuwe.zip")]) == 2
    assert "cannot open" in capsys.readouterr().err


def test_info(export_dir, capsys):
    assert main(["info", str(export_dir)]) == 0
    out = capsys.readouterr().out
    assert "layer: 2 Hollows" in out
    assert "128 x 128 blocks" in out
    assert "stone" in out
    assert "water" in out
    assert "terrain" in out
