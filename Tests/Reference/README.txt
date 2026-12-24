Reference copies for the tests only (never part of the plugin):
- Hspe218: FaceRecipes.cs / FaceMix.cs / FaceApplier.cs / face_recipes.txt exactly as HSPE 2.18.0 shipped them. Faces saved without
  a dragVersion mark must mix exactly like these.
- Ero219: FaceRecipes.cs / FaceMix.cs / FaceLimits.cs / face_recipes.txt / face_limits.csv from EroGraphy's 2.19.0
  source, before the dragVersion change. Faces saved with dragVersion="2" must mix exactly like these.
Only the namespace line was changed.
